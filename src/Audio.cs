using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
        foreach (var cue in book.Effects.Values)
            foreach (var path in cue.Paths)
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
    static Task<StorageFile> Open(string path)
    {
        byte[] bytes;
        using (var file = File.OpenRead(path))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length < 64 || file.Length > MaxFileSize)
                throw new InvalidDataException("Tamanho de áudio fora do limite.");
            bytes = reader.ReadBytes((int)file.Length);
        }
        if (bytes.Length < 64 || !OggPage(bytes, 0))
            throw new InvalidDataException("Arquivo Ogg inválido.");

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

    // Cada decodificador tem uma saída em memória, sem ligação com os alto-falantes.
    public static async Task<float[]> Decode(string path, CancellationToken cancellation = default(CancellationToken))
    {
        cancellation.ThrowIfCancellationRequested();
        var file = await Open(path).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        using (var graph = await CreateGraph().ConfigureAwait(false))
        {
            cancellation.ThrowIfCancellationRequested();
            var result = await Sight.WaitFor(graph.CreateFileInputNodeAsync(file)).ConfigureAwait(false);
            if (result.FileInputNode == null)
                throw new InvalidDataException("O Windows não conseguiu abrir o efeito.");
            using (var input = result.FileInputNode)
            using (var output = graph.CreateFrameOutputNode(Format()))
            {
                input.Stop();
                input.AddOutgoingConnection(output);
                int length = checked((int)Math.Round(input.Duration.TotalSeconds * Rate) * Channels);
                if (length <= 0 || length > MaxSamples)
                    throw new InvalidDataException("Duração do efeito fora do limite.");

                float[] samples = new float[length];
                int offset = 0;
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
                            offset += count;
                        }
                        if (offset >= length) done.TrySetResult(true);
                    }
                    catch (Exception error) { done.TrySetException(error); }
                };

                using (cancellation.Register(() => done.TrySetCanceled()))
                using (var timeout = new Timer(_ => done.TrySetException(
                    new TimeoutException("O efeito demorou demais para carregar.")), null, 6500, Timeout.Infinite))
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
                    }
                }
                return samples;
            }
        }
    }
}

sealed partial class SoundBus : IDisposable
{
    const int MaxVoices = 6;
    const int MaxDecoders = 4;
    const int MaxBytes = 192 * 1024 * 1024;
    const float Gain = 0.25f;

    sealed class Clip
    {
        public readonly float[] Samples;
        public readonly int Offset;
        public readonly int FirstSignal;
        public LinkedListNode<string> Recent;

        public Clip(float[] samples)
        {
            Samples = samples;
            int first = 0;
            while (first < samples.Length && Math.Abs(samples[first]) < 0.0001f) first++;
            if (first == samples.Length)
                throw new InvalidDataException("O efeito só contém silêncio.");
            FirstSignal = first;
            // Pula até 100 ms abaixo de -80 dBFS. Mantém 1 ms antes do ataque e o par estéreo.
            int samplesPerMs = Pcm.Rate * Pcm.Channels / 1000;
            Offset = Math.Min(100 * samplesPerMs, Math.Max(0, (first & ~1) - samplesPerMs));
        }
    }

    sealed class Request
    {
        public string Path;
        public int Generation;
        public long Deadline; // Zero indica apenas preparação em segundo plano.
    }

    struct Voice
    {
        public Clip Source;
        public int Position;
        public long Deadline;
    }

    // O callback do dispositivo só usa 'sync'. Nunca espera pelo início ou fim do AudioGraph.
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
    int count, bytes, nextPath, generation, combatStarted;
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
        bool stream;
        foreach (var path in cue.Paths)
            if (streams.TryGetValue(path, out stream) && stream) return true;
        return false;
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

        var frequent = new List<Cue>(book.All);
        foreach (int id in new[] { 12, 20, 2008, 2772, 2787, 2803 })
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

            var index = Task.Run(() => Pcm.IndexEffects(book, () => closed));
            int workers = Math.Min(MaxDecoders, Math.Max(1, Environment.ProcessorCount / 2));
            var jobs = new Task[workers];
            for (int i = 0; i < workers; i++)
                jobs[i] = Load(paths);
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
        while (!closed)
        {
            int i = Interlocked.Increment(ref nextPath) - 1;
            if (i >= paths.Count) return;
            try
            {
                var clip = new Clip(await Pcm.Decode(paths[i], shutdown.Token).ConfigureAwait(false));
                lock (sync)
                {
                    if (closed) return;
                    Remember(paths[i], clip, true);
                }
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

            Queue(clip, 0);
            return true;
        }
    }

    void Queue(Clip clip, long deadline)
    {
        if (count == MaxVoices)
        {
            Array.Copy(voices, 1, voices, 0, MaxVoices - 1);
            count--;
        }
        voices[count++] = new Voice { Source = clip, Position = clip.Offset, Deadline = deadline };
        signalTick = 0;
    }

    // O conjunto inicial fica fixo. Quando o cache enche, só os efeitos extras
    // menos recentes saem. Uma voz que já começou mantém a referência até o fim.
    void Remember(string path, Clip clip, bool pinned = false)
    {
        int size = clip.Samples.Length * sizeof(float);
        if (cache.ContainsKey(path)) return;
        while (bytes + size > MaxBytes)
        {
            if (recent.Count == 0) return;
            string oldest = recent.First.Value;
            bytes -= cache[oldest].Samples.Length * sizeof(float);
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
        Task.Run(() => PrepareVariants());
        Task.Run(async () =>
        {
            foreach (int id in new[] { 2793, 3, 4, 5, 13, 14, 6, 7, 2002, 2004, 2632, 2638,
                                       2621, 2608, 2626, 2641, 2617, 1016, 1021, 1115, 1117 })
            {
                Cue cue;
                if (!book.Effects.TryGetValue(id, out cue) || StreamInstead(cue)) continue;
                foreach (string path in cue.Paths)
                    await Prefetch(path, 144 * 1024 * 1024).ConfigureAwait(false);
            }
        });
    }

    internal async Task PrepareVariants()
    {
        foreach (string path in variants)
        {
            if (!Fast) return;
            await Prefetch(path, MaxBytes).ConfigureAwait(false);
        }
    }

    Task Prefetch(string path, int limit)
    {
        Request request;
        lock (sync)
        {
            bool stream;
            if (!Fast || bytes >= limit || cache.ContainsKey(path) || loading.ContainsKey(path) ||
                !streams.TryGetValue(path, out stream) || stream || loading.Count >= MaxDecoders - 1)
                return Task.CompletedTask;
            request = new Request { Path = path };
            loading.Add(path, request);
        }
        return DecodeRequest(request);
    }

    public bool PlayEffect(Cue cue)
    {
        Request request;
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
        lock (sync)
        {
            if (!running || !Fast || cue == null || cue.Paths == null || cue.Paths.Length == 0)
                return false;
            int n = cue.Paths.Length;
            int start = random.Next(n);
            string path = cue.Paths[start];
            bool stream;
            if (!streams.TryGetValue(path, out stream))
            {
                // Se o arquivo sumiu durante a indexação, tente outra variante local.
                path = null;
                for (int i = 1; i < n; i++)
                {
                    string other = cue.Paths[(start + i) % n];
                    if (streams.TryGetValue(other, out stream)) { path = other; break; }
                }
                if (path == null) return false;
            }
            if (stream) return false;

            // Se outra variante já está pronta, toque agora e deixe a sorteada
            // para uma próxima ocorrência, sem disparar o mesmo som duas vezes.
            Clip clip = null;
            for (int i = 0; i < n; i++)
                if (cache.TryGetValue(cue.Paths[(start + i) % n], out clip)) break;
            if (clip != null)
            {
                if (clip.Recent != null)
                {
                    recent.Remove(clip.Recent);
                    recent.AddLast(clip.Recent);
                }
                Queue(clip, deadline);
                if (cache.ContainsKey(path)) return true;
                deadline = 0;
            }
            if (loading.TryGetValue(path, out request))
            {
                // Um pedido real pode aproveitar o trabalho iniciado pela pré-carga
                // ou por outra sessão. Sem novo pedido a sessão antiga fica muda.
                if (deadline != 0 && (request.Generation != generation || request.Deadline <= Stopwatch.GetTimestamp()))
                {
                    request.Generation = generation;
                    request.Deadline = deadline;
                }
                return true;
            }
            if (loading.Count >= MaxDecoders || (deadline == 0 && loading.Count >= MaxDecoders - 1))
                return clip != null;
            request = new Request { Path = path, Generation = generation, Deadline = deadline };
            loading.Add(path, request);
        }
        Schedule(request);
        return true;
    }

    void Schedule(Request request)
    {
        Task.Run(() => DecodeRequest(request));
    }

    async Task DecodeRequest(Request request)
    {
        Clip clip = null;
        try
        {
            clip = new Clip(await Pcm.Decode(request.Path, shutdown.Token).ConfigureAwait(false));
        }
        catch (Exception) { } // Um arquivo inválido não interrompe as outras variantes.
        lock (sync)
        {
            loading.Remove(request.Path);
            if (!Fast || clip == null) return;
            Remember(request.Path, clip);
            if (running && request.Generation == generation && request.Deadline > Stopwatch.GetTimestamp())
                Queue(clip, request.Deadline);
        }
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
                    for (int i = 0; i < n; i++) mix[i] += samples[voice.Position + i] * Gain;
                    voice.Position += n;
                    if (voice.Position < samples.Length) voices[remaining++] = voice;
                }
                Array.Clear(voices, remaining, count - remaining);
                count = remaining;
            }
            for (int i = 0; i < length; i++) mix[i] = Math.Max(-1f, Math.Min(1f, mix[i]));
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
