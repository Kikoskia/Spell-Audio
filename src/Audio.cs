using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.MediaProperties;
using Windows.Media.Render;
using Windows.Storage;
using Windows.Storage.Streams;

// Interface do Windows para obter o endereço do buffer de um AudioFrame.
[ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMemoryBufferByteAccess
{
    void GetBuffer(out IntPtr address, out uint capacity);
}

static class Pcm
{
    public const int Rate = 48000;
    public const int Channels = 2;
    const int MaxSamples = 2000000;
    const int MaxFileSize = 5000000;

    // A posição da última página Vorbis é dada em amostras por canal.
    // Lemos só o início e até uma página no fim, antes de iniciar a captura.
    static bool LongEffect(string path, byte[] page)
    {
        using (var file = File.OpenRead(path))
        {
            if (file.Length > MaxFileSize) return true;
            if (file.Length < 300 || !ReadBlock(file, page, 300)) return false;
            int packet = 27 + page[26];
            if (!OggPage(page, 0) || page[packet] != 1 || page[packet + 1] != 'v' ||
                page[packet + 2] != 'o' || page[packet + 3] != 'r' || page[packet + 4] != 'b' ||
                page[packet + 5] != 'i' || page[packet + 6] != 's') return false;
            uint rate = BitConverter.ToUInt32(page, packet + 12);
            uint serial = BitConverter.ToUInt32(page, 14);
            if (rate == 0) return false;
            int bytes = (int)Math.Min(page.Length, file.Length);
            file.Seek(-bytes, SeekOrigin.End);
            if (!ReadBlock(file, page, bytes)) return false;
            for (int pos = bytes - 27; pos >= 0; pos--)
            {
                if (!OggPage(page, pos) || (page[pos + 5] & 4) == 0 ||
                    BitConverter.ToUInt32(page, pos + 14) != serial) continue;
                long samples = BitConverter.ToInt64(page, pos + 6);
                return samples * (double)Rate * Channels / rate > MaxSamples;
            }
            return false;
        }
    }

    static bool ReadBlock(Stream file, byte[] buffer, int length)
    {
        for (int offset = 0; offset < length; )
        {
            int n = file.Read(buffer, offset, length - offset);
            if (n == 0) return false;
            offset += n;
        }
        return true;
    }

    static bool OggPage(byte[] bytes, int pos)
    {
        return bytes[pos] == 'O' && bytes[pos + 1] == 'g' &&
               bytes[pos + 2] == 'g' && bytes[pos + 3] == 'S';
    }

    public static Dictionary<string, bool> IndexEffects(Catalog book, Func<bool> stopped)
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var page = new byte[27 + 255 + 255 * 255];
        foreach (var path in book.LocalClips.Values)
            {
                if (stopped()) return result;
                if (result.ContainsKey(path)) continue;
                try { result.Add(path, LongEffect(path, page)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        return result;
    }

    public static AudioEncodingProperties Format()
    {
        var format = AudioEncodingProperties.CreatePcm(Rate, Channels, 32);
        format.Subtype = MediaEncodingSubtypes.Float;
        return format;
    }

    public static async Task<AudioGraph> CreateGraph()
    {
        var settings = new AudioGraphSettings(AudioRenderCategory.GameEffects)
        {
            QuantumSizeSelectionMode = QuantumSizeSelectionMode.LowestLatency,
            EncodingProperties = Format()
        };
        var result = await Sight.WaitFor(AudioGraph.CreateAsync(settings)).ConfigureAwait(false);
        if (result.Graph == null)
            throw new InvalidOperationException("O Windows não conseguiu iniciar o áudio.");
        return result.Graph;
    }

    public static IntPtr Address(IMemoryBufferReference reference, int count)
    {
        IntPtr address;
        uint capacity;
        ((IMemoryBufferByteAccess)reference).GetBuffer(out address, out capacity);
        if (address == IntPtr.Zero || capacity < checked(count * sizeof(float)))
            throw new InvalidDataException("Buffer de áudio inválido.");
        return address;
    }

    // Apresenta o Ogg ao decodificador do Windows sem criar uma cópia no disco.
    internal static byte[] ReadOgg(string path)
    {
        byte[] bytes;
        if ((File.GetAttributes(path) & System.IO.FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Use um arquivo de som local.");
        using (var file = File.OpenRead(path))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length < 64 || file.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Tamanho de áudio fora do limite.");
            bytes = reader.ReadBytes((int)file.Length);
            if (bytes.Length != file.Length) throw new EndOfStreamException();
        }
        if (bytes.Length < 64 || !OggPage(bytes, 0))
            throw new InvalidDataException("Arquivo Ogg inválido.");

        return bytes;
    }

    static Task<StorageFile> Open(byte[] bytes)
    {
        return Sight.WaitFor(StorageFile.CreateStreamedFileAsync("efeito.ogg", async request =>
        {
            try
            {
                using (var writer = new DataWriter(request))
                {
                    writer.WriteBytes(bytes);
                    await Sight.WaitFor(writer.StoreAsync()).ConfigureAwait(false);
                    writer.DetachStream();
                }
                request.Dispose();
            }
            catch
            {
                // O Windows pode ter encerrado a solicitação durante o cancelamento.
                try { request.FailAndClose(StreamedFileFailureMode.Failed); }
                catch (Exception) { }
            }
        }, null));
    }

    // Cada tarefa usa seu próprio grafo em série. A entrada e a saída são
    // exclusivas de um efeito. Acertos no cache não criam grafos de conversão.
    internal sealed class Decoder : IDisposable
    {
        AudioGraph graph;
        byte[] scratch;

        // Um único buffer por tarefa. Arquivos grandes não ficam retidos após a leitura.
        internal byte[] Scratch(int length)
        {
            if (length > 2 * 1024 * 1024) return new byte[length];
            if (scratch == null || scratch.Length < length)
            {
                int size = 65536;
                while (size < length) size *= 2;
                scratch = new byte[size];
            }
            return scratch;
        }

        internal async Task<float[]> Decode(byte[] bytes, CancellationToken cancel)
        {
            // Sem saída física o grafo pode correr à frente do codec e inserir
            // blocos de zeros. Não corte silêncio intencional. Confira a posição
            // dos blocos numa nova leitura, com mais tempo para o codec.
            List<int> previous = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                float[] samples = await ReadOnce(bytes, cancel, attempt).ConfigureAwait(false);
                var gaps = BlankBlocks(samples);
                if (gaps.Count == 0 || (previous != null && previous.SequenceEqual(gaps))) return samples;
                previous = gaps;
            }
            throw new InvalidDataException("O Windows entregou blocos de áudio inconsistentes.");
        }

        internal static List<int> BlankBlocks(float[] samples)
        {
            // Uma lacuna pode ocupar só parte de um quadro do Windows.
            const int block = Rate * Channels / 1000;
            var result = new List<int>();
            for (int i = 0; i <= samples.Length - block; i += block)
            {
                int end = i + block, at = i;
                while (at < end && samples[at] == 0) at++;
                if (at == end) result.Add(i);
            }
            return result;
        }

        async Task<float[]> ReadOnce(byte[] bytes, CancellationToken cancel, int attempt)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (graph == null) graph = await CreateGraph().ConfigureAwait(false);
                return await FromMemory(bytes, cancel, attempt).ConfigureAwait(false);
            }
            catch (Exception)
            {
                Dispose();
                cancel.ThrowIfCancellationRequested();
            }
            // Mantém o caminho anterior para versões do Windows e codecs
            // que não consigam abrir a origem em memória.
            return await DecodeFile(bytes, cancel, attempt).ConfigureAwait(false);
        }

        async Task<float[]> FromMemory(byte[] bytes, CancellationToken cancel, int attempt)
        {
            using (var stream = new InMemoryRandomAccessStream())
            {
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(bytes);
                    await Sight.WaitFor(writer.StoreAsync()).ConfigureAwait(false);
                    writer.DetachStream();
                }
                stream.Seek(0);
                cancel.ThrowIfCancellationRequested();
                using (var source = Windows.Media.Core.MediaSource.CreateFromStream(stream, "audio/ogg"))
                {
                    var result = await Sight.WaitFor(graph.CreateMediaSourceAudioInputNodeAsync(source)).ConfigureAwait(false);
                    using (var input = result.Node)
                    {
                        if (input == null) throw new InvalidDataException("Falha ao ler o efeito em memória.");
                        return await ReadFrames(graph, input, input.Duration, cancel, attempt).ConfigureAwait(false);
                    }
                }
            }
        }

        public void Dispose()
        {
            var previous = graph;
            graph = null;
            if (previous != null)
                try { previous.Dispose(); } catch (COMException) { }
        }
    }

    internal static async Task<float[]> DecodeFile(byte[] bytes, CancellationToken cancellation, int attempt = 0)
    {
        cancellation.ThrowIfCancellationRequested();
        var file = await Open(bytes).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        using (var graph = await CreateGraph().ConfigureAwait(false))
        {
            cancellation.ThrowIfCancellationRequested();
            var result = await Sight.WaitFor(graph.CreateFileInputNodeAsync(file)).ConfigureAwait(false);
            if (result.FileInputNode == null)
                throw new InvalidDataException("O Windows não conseguiu abrir o efeito.");
            using (var input = result.FileInputNode)
                return await ReadFrames(graph, input, input.Duration, cancellation, attempt).ConfigureAwait(false);
        }
    }

    // O grafo pode parar de entregar quadros. Nesse caso não espere o prazo inteiro
    // de um efeito longo antes de tentar a outra forma de decodificação.
    internal sealed class DecodeProgress
    {
        readonly int limit;
        int previous;
        long lastChange;

        internal DecodeProgress(int samples) { limit = samples > MaxSamples ? 50000 : 9000; }

        internal bool Expired(long elapsed, int position)
        {
            if (position > previous)
            {
                previous = position;
                lastChange = elapsed;
            }
            return elapsed >= limit || elapsed - lastChange >= 2000;
        }
    }

    static async Task<float[]> ReadFrames(AudioGraph graph, IAudioInputNode input, TimeSpan duration,
        CancellationToken cancellation, int attempt)
    {
        using (var timer = Pulse.NewTimer())
        using (var output = graph.CreateFrameOutputNode(Format()))
        {
            input.Stop();
            input.AddOutgoingConnection(output);
            int length = checked((int)Math.Round(duration.TotalSeconds * Rate) * Channels);
            if (length <= 0 || length > 120 * Rate * Channels)
                throw new InvalidDataException("Duração do efeito fora do limite.");

            float[] samples = new float[length];
            int offset = 0;
            int interval = Rate * Channels * (attempt == 0 ? 200 : attempt == 1 ? 100 : 60) / 1000;
            int next = interval;
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            TypedEventHandler<AudioGraph, object> read = delegate
            {
                if (done.Task.IsCompleted) return;
                try
                {
                    using (var frame = output.GetFrame())
                    using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Read))
                    using (var reference = buffer.CreateReference())
                    {
                        int count = Math.Min(length - offset, (int)buffer.Length / sizeof(float));
                        if (count == 0) return;
                        Marshal.Copy(Address(reference, count), samples, offset, count);
                        Volatile.Write(ref offset, offset + count);
                    }
                    if (offset >= length) done.TrySetResult(true);
                    else if (offset >= next)
                    {
                        next = offset + interval;
                        Pulse.NativeTimer.YieldToCodec(timer, attempt == 0 ? 500 : attempt == 1 ? 1200 : 3500);
                    }
                }
                catch (Exception error) { done.TrySetException(error); }
            };

            var progress = new DecodeProgress(length);
            var elapsed = Stopwatch.StartNew();
            using (cancellation.Register(() => done.TrySetCanceled()))
            using (var timeout = new Timer(_ =>
            {
                lock (progress)
                {
                    int position = Volatile.Read(ref offset);
                    if (position < length && !done.Task.IsCompleted && progress.Expired(elapsed.ElapsedMilliseconds, position))
                        done.TrySetException(new TimeoutException("O efeito demorou demais para carregar."));
                }
            }, null, 1000, 1000))
            {
                cancellation.ThrowIfCancellationRequested();
                graph.QuantumStarted += read;
                try
                {
                    input.Start();
                    graph.Start();
                    await done.Task.ConfigureAwait(false);
                }
                finally
                {
                    graph.QuantumStarted -= read;
                    graph.Stop();
                    graph.ResetAllNodes();
                }
            }
            return samples;
        }
    }
}

sealed partial class SoundBus : IDisposable
{
    const int MaxVoices = 40;
    const int MaxDecoders = 4;
    const int MiB = 1024 * 1024;
    const int MaxBytes = 768 * MiB;
    const int PrefetchWorkers = MaxDecoders - 1;

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Size, Load;
        public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended;
    }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    static int Budget()
    {
        var state = new MemoryStatus { Size = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
        if (!GlobalMemoryStatusEx(ref state)) return 192 * MiB;
        ulong free = state.Available / MiB;
        if (free >= 3072 && state.Total / MiB >= 7680) return MaxBytes;
        if (free >= 2048) return 384 * MiB;
        return (free >= 1024 ? 192 : 96) * MiB;
    }

    // PCM estéreo de 16 bits em memória. A soma das vozes usa ponto flutuante.
    sealed class Clip
    {
        public readonly short[] Samples;
        public readonly int Offset;
        public readonly int FirstSignal;
        public LinkedListNode<string> Recent;

        public Clip(short[] samples, int firstSignal)
        {
            Samples = samples;
            FirstSignal = firstSignal;
            Offset = StartAt(firstSignal);
        }

        public Clip(float[] samples)
        {
            Samples = new short[samples.Length];
            int first = samples.Length;
            for (int i = 0; i < samples.Length; i++)
            {
                float value = samples[i];
                if (first == samples.Length && Math.Abs(value) >= 0.0001f) first = i;
                Samples[i] = value >= 1 ? short.MaxValue : value <= -1 ? short.MinValue :
                    (short)(value * 32767f + (value < 0 ? -0.5f : 0.5f));
            }
            if (first == samples.Length)
                throw new InvalidDataException("O efeito só contém silêncio.");
            FirstSignal = first;
            Offset = StartAt(first);
        }

        static int StartAt(int first)
        {
            // Pula até 100 ms abaixo de -80 dBFS. Mantém 1 ms antes do ataque e o par estéreo.
            int samplesPerMs = Pcm.Rate * Pcm.Channels / 1000;
            return Math.Min(100 * samplesPerMs, Math.Max(0, (first & ~1) - samplesPerMs));
        }
    }

    sealed class Request
    {
        public string Path;
        public int Generation;
        public int Id;
        public float Pan;
        public long Deadline; // Zero indica apenas preparação em segundo plano.
    }

    struct Voice
    {
        public Clip Source;
        public int Position, Group, Priority;
        public float Left, Right;
        public long Deadline;
    }

    // O callback do dispositivo só usa 'sync'. Nunca espera pelo início ou fim do AudioGraph.
    readonly int budget = Budget();
    readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    volatile bool filled;
    int available;
    internal Task Completion { get; private set; }

    public string CacheStatus
    {
        get
        {
            lock (sync)
            {
                if (closed) return "Áudio desligado";
                if (available == 0) return "Preparando sons";
                string state = cache.Count == available ? "Pronto" : !filled ? "Carregando" :
                    failed.Count > 0 ? "Cache parcial" : "Cache adaptativo";
                string extra = disk == null ? "" : disk.Limited ? " • Disco indisponível" :
                    disk.Restored > 0 ? " • " + disk.Restored + " reutilizados" : " • " + disk.Saved + " salvos";
                return string.Format("{0} • {1}/{2} sons • {3} MiB", state, cache.Count, available, bytes / MiB) + extra;
            }
        }
    }

    readonly object lifecycle = new object();
    readonly object sync = new object();
    readonly Dictionary<string, Clip> cache = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Request> loading = new Dictionary<string, Request>(StringComparer.OrdinalIgnoreCase);
    readonly List<string> variants = new List<string>();
    readonly LinkedList<string> recent = new LinkedList<string>();
    readonly CancellationTokenSource shutdown = new CancellationTokenSource();
    Dictionary<string, bool> streams;
    readonly Voice[] voices = new Voice[MaxVoices];
    readonly Random random = new Random();
    float[] mix = new float[4096];
    int count, bytes, nextPath, generation, combatStarted, saving;
    long signalTick;
    AudioGraph graph;
    AudioFrameInputNode feed;
    AudioDeviceOutputNode sink;
    volatile bool closed, ready, running;
    volatile string error = "";
    bool preparing;
    bool muted;

    public bool Fast { get { return ready && !closed && error.Length == 0; } }
    public string Error { get { return error; } }
    public int Total { get; private set; }
    public int Cached { get { lock (sync) return cache.Count; } }
    public int Period { get; private set; }
    public double MemoryMB { get { lock (sync) return bytes / 1048576d; } }
    public long SignalTick { get { lock (sync) return signalTick; } }

    public bool StreamInstead(Cue cue)
    {
        if (!Fast || cue == null || cue.Paths == null) return false;
        lock (sync)
        {
            bool stream;
            foreach (var path in cue.Paths)
                if (streams.TryGetValue(path, out stream) && stream && !cache.ContainsKey(path)) return true;
            return false;
        }
    }

    public async Task Warm(Catalog book, bool testOnly = false)
    {
        lock (lifecycle)
        {
            if (closed) return;
            if (preparing) throw new InvalidOperationException("Esta saída de áudio já foi configurada.");
            preparing = true;
            muted = testOnly;
        }

        if (!testOnly || testCache != null) disk = new LocalCache(testCache);
        available = book.LocalClips.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var frequent = new List<Cue>(book.All);
        foreach (int id in new[] { 12, 20, 2008, 2771, 2772, 2787, 2803 })
        {
            Cue cue;
            if (book.Effects.TryGetValue(id, out cue)) frequent.Add(cue);
        }
        // Primeiro garanta uma versão por evento. Uma só gravação pode atender
        // a várias magias. As outras versões entram depois de liberar Iniciar.
        var paths = new List<string>();
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        frequent.Sort((a, b) => a.Paths.Length.CompareTo(b.Paths.Length));
        foreach (var cue in frequent)
        {
            if (Array.Exists(cue.Paths, selected.Contains)) continue;
            selected.Add(cue.Paths[0]);
            paths.Add(cue.Paths[0]);
        }
        foreach (var cue in frequent)
            foreach (var path in cue.Paths)
                if (selected.Add(path)) variants.Add(path);
        Total = paths.Count;

        AudioGraph device = null;
        AudioFrameInputNode input = null;
        AudioDeviceOutputNode output = null;
        try
        {
            // A inspeção dos arquivos não depende da saída física.
            var index = Task.Run(() => Pcm.IndexEffects(book, () => closed));
            device = await Pcm.CreateGraph().ConfigureAwait(false);
            if (closed) return;
            var result = await Sight.WaitFor(device.CreateDeviceOutputNodeAsync()).ConfigureAwait(false);
            output = result.DeviceOutputNode;
            if (output == null)
            {
                error = "Confira a saída de som do Windows e abra o aplicativo de novo.";
                return;
            }
            if (muted) output.OutgoingGain = 0;
            input = device.CreateFrameInputNode(Pcm.Format());
            input.AddOutgoingConnection(output);
            Period = device.SamplesPerQuantum;

            int workers = Math.Min(MaxDecoders, Math.Max(1, Environment.ProcessorCount / 2));
            var jobs = new Task[workers];
            for (int i = 0; i < workers; i++)
                jobs[i] = Task.Run(() => Load(paths));
            await Task.WhenAll(jobs).ConfigureAwait(false);
            streams = await index.ConfigureAwait(false);
            if (!closed && Cached < Total)
            {
                // Uma primeira versão danificada não invalida as demais.
                if (Cached > 0 && Total - Cached <= 8)
                {
                    var retry = new List<string>();
                    lock (sync)
                        foreach (string path in paths)
                            if (!cache.ContainsKey(path)) retry.Add(path);
                    nextPath = 0;
                    await Load(retry).ConfigureAwait(false);
                }
                var tried = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
                foreach (var cue in frequent)
                {
                    if (closed) return;
                    foreach (var path in cue.Paths)
                    {
                        lock (sync) if (Array.Exists(cue.Paths, cache.ContainsKey)) break;
                        if (!tried.Add(path)) continue;
                        if (Cached == 0 && tried.Count > paths.Count + 4) break;
                        nextPath = 0;
                        await Load(new List<string> { path }).ConfigureAwait(false);
                    }
                }
            }

            lock (lifecycle)
            {
                if (closed) return;
                if (Cached == 0)
                {
                    error = "Nenhum efeito carregado. Confira a pasta do Tibia e o suporte a Ogg Vorbis no Windows.";
                    return;
                }
                device.UnrecoverableErrorOccurred += DeviceError;
                input.QuantumStarted += Mix;
                graph = device;
                feed = input;
                sink = output;
                device = null;
                input = null;
                output = null;
                ready = true;
            }
        }
        catch (Exception)
        {
            if (!closed) error = "Não foi possível preparar o áudio. Confira a saída de som do Windows.";
        }
        finally
        {
            Release(input);
            Release(output);
            Release(device);
        }
    }

    async Task Load(List<string> paths)
    {
        using (var decoder = new Pcm.Decoder())
        while (!closed)
        {
            int i = Interlocked.Increment(ref nextPath) - 1;
            if (i >= paths.Count) return;
            try
            {
                var entry = await GetClip(paths[i], shutdown.Token, decoder).ConfigureAwait(false);
                lock (sync)
                {
                    if (closed) return;
                    Remember(paths[i], entry.Sound, true);
                }
                if (entry.SaveKey != null) disk.Save(entry.SaveKey, entry.Sound, decoder);
            }
            catch (Exception)
            {
                // Uma variante inválida não impede o uso das demais. Cached e Total indicam falhas.
            }
        }
    }

    void DeviceError(AudioGraph sender, AudioGraphUnrecoverableErrorOccurredEventArgs args)
    {
        if (!closed) error = "A saída de áudio foi interrompida. Confira o dispositivo e reabra o aplicativo.";
    }

    public void Start()
    {
        lock (lifecycle)
        {
            if (!Fast || running) return;
            running = true;
            try { graph.Start(); }
            catch (Exception)
            {
                running = false;
                error = "Falha ao iniciar a saída de áudio.";
            }
        }
    }

    public void Stop()
    {
        lock (lifecycle)
        {
            if (!running) return;
            running = false;
            Clear();
            try
            {
                graph.Stop();
                graph.ResetAllNodes();
            }
            catch (Exception) { error = "A saída de áudio foi desconectada. Reabra o aplicativo."; }
        }
    }

    public void Clear()
    {
        lock (sync)
        {
            generation++;
            Array.Clear(voices, 0, count);
            count = 0;
            signalTick = 0;
        }
    }

    public bool HasSound(Cue cue)
    {
        lock (sync)
        {
            if (!Fast || cue == null || cue.Paths == null) return false;
            foreach (var path in cue.Paths)
                if (cache.ContainsKey(path)) return true;
            return false;
        }
    }

    // Nenhum acesso a disco, decodificação ou alocação por magia no caminho de reprodução.
    public bool Play(Cue cue, int variant = -1)
    {
        lock (sync)
        {
            if (!running || !Fast || cue == null || cue.Paths == null || cue.Paths.Length == 0)
                return false;
            int n = cue.Paths.Length;
            if (variant >= n || variant < -1) return false;
            int start = variant < 0 ? random.Next(n) : variant;
            Clip clip = null;
            int attempts = variant < 0 ? n : 1;
            for (int i = 0; i < attempts; i++)
                if (cache.TryGetValue(cue.Paths[(start + i) % n], out clip)) break;
            if (clip == null) return false;

            Queue(clip, 0, cue.Id, 0);
            return true;
        }
    }

    // Cada grupo tem sua própria reserva. Uma fala de criatura nunca corta uma magia.
    static readonly int[] Capacity = { 24, 8, 4, 4 };
    static readonly float[] Level = { .25f, .20f, .13f, .23f };

    static int GroupOf(int id, bool ambient)
    {
        if (ambient || id < 0) return 2;
        if (id == 2771 || id == 2772) return 3;
        if ((id >= 100 && id <= 107) || id == 2742 || id == 2744 || id == 2769 ||
            id == 2814 || id == 2815) return 1;
        if (id >= 2650 && id < 2771) return 2;
        if (id >= 2772) return 3;
        if (id >= 2500) return 1;
        return 0;
    }

    static int Importance(int id)
    {
        if (id == 2771 || id == 2772 || id == 2008) return 3;
        if ((id >= 1000 && id < 2000) || (id >= 2600 && id < 2650) || id == 2793) return 2;
        return 1;
    }

    void Queue(Clip clip, long deadline, int id, float pan)
    {
        // Tanto as magias quanto os demais efeitos renovam a posição no cache.
        if (clip.Recent != null && clip.Recent != recent.Last)
        {
            recent.Remove(clip.Recent);
            recent.AddLast(clip.Recent);
        }
        int group = GroupOf(id, clip.Samples.Length > 2000000);
        int priority = Importance(id);
        int active = 0, victim = -1;
        for (int i = 0; i < count; i++)
        {
            if (voices[i].Group != group) continue;
            active++;
            if (victim < 0 || voices[i].Priority < voices[victim].Priority) victim = i;
        }
        if (active >= Capacity[group])
        {
            if (priority < voices[victim].Priority) return;
            Array.Copy(voices, victim + 1, voices, victim, count - victim - 1);
            count--;
        }
        pan = float.IsNaN(pan) ? 0 : Math.Max(-1, Math.Min(1, pan));
        float gain = Level[group] / 32768f;
        voices[count++] = new Voice
        {
            Source = clip, Position = clip.Offset, Deadline = deadline,
            Group = group, Priority = priority,
            Left = gain * Math.Min(1, 1 - pan),
            Right = gain * Math.Min(1, 1 + pan)
        };
        signalTick = 0;
    }

    // Até 80% da escala o ganho é linear. O restante se aproxima de ±1 sem corte brusco.
    static float Limit(float sample)
    {
        float peak = Math.Abs(sample);
        if (peak <= .8f) return sample;
        float extra = peak - .8f;
        float limited = .8f + extra / (1 + 5 * extra);
        return sample < 0 ? -limited : limited;
    }

    // O conjunto inicial fica fixo. Quando o cache enche, só os efeitos extras
    // menos recentes saem. Uma voz que já começou mantém a referência até o fim.
    void Remember(string path, Clip clip, bool pinned = false)
    {
        int size = clip.Samples.Length * sizeof(short);
        if (cache.ContainsKey(path)) return;
        while (bytes + size > budget)
        {
            if (recent.Count == 0) return;
            string oldest = recent.First.Value;
            bytes -= cache[oldest].Samples.Length * sizeof(short);
            cache.Remove(oldest);
            recent.RemoveFirst();
        }
        cache.Add(path, clip);
        if (!pinned) clip.Recent = recent.AddLast(path);
        bytes += size;
    }

    // A preparação usa a mesma fila dos pedidos reais, sem decodificar duas
    // vezes o mesmo arquivo nem ultrapassar o limite de quatro trabalhos.
    public void PrepareCombat(Catalog book)
    {
        if (!Fast || Interlocked.Exchange(ref combatStarted, 1) != 0) return;
        Completion = Task.Run(() => Fill(book));
    }

    async Task Fill(Catalog book)
    {
        try
        {
            var queue = new List<string>();
            var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int id in new[] { 2793, 3, 4, 5, 13, 14, 6, 7, 2002, 2004, 2632, 2638,
                                       2621, 2608, 2626, 2641, 2617, 1016, 1021, 1115, 1117 })
            {
                Cue cue;
                if (!book.Effects.TryGetValue(id, out cue)) continue;
                foreach (var path in cue.Paths)
                    if (selected.Add(path)) queue.Add(path);
            }
            foreach (var path in variants)
                if (selected.Add(path)) queue.Add(path);

            // Antes das demais variações, dê prioridade a pelo menos uma opção
            // de cada evento. Deixe os sons mais longos para o final.
            foreach (var cue in book.Effects.Values.OrderBy(c => c.Paths.Length))
            {
                if (Array.Exists(cue.Paths, selected.Contains)) continue;
                selected.Add(cue.Paths[0]);
                queue.Add(cue.Paths[0]);
            }
            foreach (string path in book.LocalClips.Values)
                if (selected.Add(path)) queue.Add(path);

            string[] paths = queue.Where(streams.ContainsKey).OrderBy(p => streams[p]).ToArray();
            lock (sync)
                foreach (string missing in queue.Where(p => !streams.ContainsKey(p))) failed.Add(missing);
            await Batch(paths).ConfigureAwait(false);
            // Uma falha transitória do codec merece uma segunda tentativa limitada.
            string[] retry;
            lock (sync) retry = failed.Where(streams.ContainsKey).Take(24).ToArray();
            if (Fast && retry.Length > 0) await Batch(retry).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (Fast) lock (sync) failed.Add("");
        }
        finally { filled = true; }
    }

    async Task Batch(string[] paths)
    {
        int next = -1;
        int workers = Math.Min(PrefetchWorkers, Math.Max(1, Environment.ProcessorCount / 2));
        var tasks = new Task[workers];
        for (int w = 0; w < workers; w++)
        {
            tasks[w] = Task.Run(async () =>
            {
                using (var decoder = new Pcm.Decoder())
                while (Fast)
                {
                    int index = Interlocked.Increment(ref next);
                    if (index >= paths.Length) return;
                    string path = paths[index];
                    lock (sync)
                    {
                        if (bytes >= budget - MiB) return;
                        if (streams[path] && budget < MaxBytes) return;
                    }
                    await Prefetch(path, decoder).ConfigureAwait(false);
                }
            });
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    internal async Task PrepareVariants()
    {
        using (var decoder = new Pcm.Decoder())
        foreach (string path in variants)
        {
            if (!Fast) return;
            await Prefetch(path, decoder).ConfigureAwait(false);
        }
    }

    async Task Prefetch(string path, Pcm.Decoder decoder)
    {
        Request request = null;
        while (request == null)
        {
            lock (sync)
            {
                if (!Fast || cache.ContainsKey(path) || loading.ContainsKey(path) ||
                    !streams.ContainsKey(path)) return;
                if (loading.Count + saving < PrefetchWorkers)
                {
                    request = new Request { Path = path };
                    loading.Add(path, request);
                }
            }
            if (request == null) await Task.Delay(20).ConfigureAwait(false);
        }
        await DecodeRequest(request, decoder).ConfigureAwait(false);
    }

    public bool PlayEffect(Cue cue)
    {
        if (cue == null) return false;
        bool stream;
        return TryEffect(cue.Id, cue.Paths, 0, out stream);
    }

    // A tela só precisa abrir um player auxiliar se a versão longa ainda não
    // estiver em memória. Um pedido atrasado não deve virar música de fundo.
    public bool Effect(int id, string[] paths, float pan)
    {
        bool stream;
        TryEffect(id, paths, pan, out stream);
        return !stream;
    }

    bool TryEffect(int id, string[] paths, float pan, out bool stream)
    {
        stream = false;
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
        Request request;
        lock (sync)
        {
            if (!running || !Fast || paths == null || paths.Length == 0) return false;
            int n = paths.Length;
            int start = random.Next(n);
            string path = null;
            bool firstLong = false;
            Clip clip = null;
            for (int i = 0; i < n; i++)
            {
                string candidate = paths[(start + i) % n];
                bool large;
                if (string.IsNullOrEmpty(candidate) || !streams.TryGetValue(candidate, out large)) continue;
                if (path == null) { path = candidate; firstLong = large; }
                if (cache.TryGetValue(candidate, out clip)) break;
            }
            if (path == null) return false;
            if (clip != null)
            {
                Queue(clip, deadline, id, pan);
                if (cache.ContainsKey(path) || firstLong) return true;
                deadline = 0;
            }
            if (firstLong) { stream = true; return false; }
            if (loading.TryGetValue(path, out request))
            {
                if (deadline != 0 && (request.Generation != generation || request.Deadline <= Stopwatch.GetTimestamp()))
                {
                    request.Generation = generation;
                    request.Deadline = deadline;
                    request.Id = id;
                    request.Pan = pan;
                }
                return true;
            }
            int busy = loading.Count + saving;
            if (busy >= MaxDecoders || (deadline == 0 && busy >= PrefetchWorkers))
                return clip != null;
            request = new Request { Path = path, Id = id, Pan = pan, Generation = generation, Deadline = deadline };
            loading.Add(path, request);
        }
        Schedule(request);
        return true;
    }

    void Schedule(Request request)
    {
        Task.Run(async () =>
        {
            using (var decoder = new Pcm.Decoder())
                await DecodeRequest(request, decoder).ConfigureAwait(false);
        });
    }

    async Task DecodeRequest(Request request, Pcm.Decoder decoder)
    {
        Loaded entry = new Loaded();
        try
        {
            entry = await GetClip(request.Path, shutdown.Token, decoder).ConfigureAwait(false);
        }
        catch (Exception) { } // Um arquivo inválido não interrompe as outras variantes.
        lock (sync)
        {
            loading.Remove(request.Path);
            if (!Fast) return;
            var clip = entry.Sound;
            if (clip == null) { failed.Add(request.Path); return; }
            failed.Remove(request.Path);
            if (request.Deadline != 0 || bytes + clip.Samples.Length * sizeof(short) <= budget)
                Remember(request.Path, clip);
            if (running && request.Generation == generation && request.Deadline > Stopwatch.GetTimestamp())
                Queue(clip, request.Deadline, request.Id, request.Pan);
            if (entry.SaveKey == null) return;
            saving++;
        }
        // Entrega o som antes de gravar. A tarefa ainda ocupa uma vaga até o fim da escrita.
        try { disk.Save(entry.SaveKey, entry.Sound, decoder); }
        finally { lock (sync) saving--; }
    }

    void Mix(AudioFrameInputNode sender, FrameInputNodeQuantumStartedEventArgs args)
    {
        if (!running || !Fast) return;
        try
        {
            int length = checked((int)args.RequiredSamples * Pcm.Channels);
            if (length == 0) return;
            lock (sync)
            {
                if (!running || count == 0) return;
                if (mix.Length < length) mix = new float[length];
                else Array.Clear(mix, 0, length);
                int remaining = 0;
                for (int v = 0; v < count; v++)
                {
                    var voice = voices[v];
                    if (voice.Deadline != 0)
                    {
                        if (Stopwatch.GetTimestamp() > voice.Deadline) continue;
                        voice.Deadline = 0;
                    }
                    var samples = voice.Source.Samples;
                    int n = Math.Min(length, samples.Length - voice.Position);
                    if (v == count - 1 && signalTick == 0 && voice.Position + n > voice.Source.FirstSignal)
                        signalTick = Stopwatch.GetTimestamp();
                    for (int i = 0, p = voice.Position; i < n; i += 2, p += 2)
                    {
                        mix[i] += samples[p] * voice.Left;
                        mix[i + 1] += samples[p + 1] * voice.Right;
                    }
                    voice.Position += n;
                    if (voice.Position < samples.Length) voices[remaining++] = voice;
                }
                Array.Clear(voices, remaining, count - remaining);
                count = remaining;
            }
            for (int i = 0; i < length; i++) mix[i] = Limit(mix[i]);
            if (muted) Array.Clear(mix, 0, length);
            var frame = new AudioFrame((uint)length * sizeof(float));
            try
            {
                using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Write))
                using (var reference = buffer.CreateReference())
                {
                    Marshal.Copy(mix, 0, Pcm.Address(reference, length), length);
                    buffer.Length = (uint)length * sizeof(float);
                }
                sender.AddFrame(frame);
            }
            catch
            {
                frame.Dispose();
                throw;
            }
        }
        catch (Exception)
        {
            if (running && !closed) error = "A reprodução falhou. Confira a saída de som e reabra o aplicativo.";
        }
    }

    static void Release(IDisposable resource)
    {
        if (resource == null) return;
        try { resource.Dispose(); }
        catch (COMException) { } // A saída pode ter sido removida do Windows.
    }

    public void Dispose()
    {
        lock (lifecycle)
        {
            if (closed) return;
            closed = true;
            shutdown.Cancel();
            shutdown.Dispose();
            Stop();
            try { if (feed != null) feed.QuantumStarted -= Mix; }
            catch (COMException) { } // Dispositivo desconectado durante o fechamento.
            try { if (graph != null) graph.UnrecoverableErrorOccurred -= DeviceError; }
            catch (COMException) { }
            Release(feed);
            Release(sink);
            Release(graph);
            lock (sync)
            {
                cache.Clear();
                recent.Clear();
                bytes = 0;
            }
        }
    }
}
