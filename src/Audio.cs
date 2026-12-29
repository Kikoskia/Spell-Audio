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
            if (file.Length < 64 || file.Length > 5000000)
                throw new InvalidDataException("Tamanho de áudio fora do limite.");
            bytes = reader.ReadBytes((int)file.Length);
        }
        if (bytes.Length < 64 || bytes[0] != 'O' || bytes[1] != 'g' || bytes[2] != 'g' || bytes[3] != 'S')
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
    public static async Task<float[]> Decode(string path)
    {
        var file = await Open(path).ConfigureAwait(false);
        using (var graph = await CreateGraph().ConfigureAwait(false))
        {
            var result = await Sight.WaitFor(graph.CreateFileInputNodeAsync(file)).ConfigureAwait(false);
            if (result.FileInputNode == null)
                throw new InvalidDataException("O Windows não conseguiu abrir o efeito.");
            using (var input = result.FileInputNode)
            using (var output = graph.CreateFrameOutputNode(Format()))
            {
                input.Stop();
                input.AddOutgoingConnection(output);
                int length = checked((int)Math.Round(input.Duration.TotalSeconds * Rate) * Channels);
                if (length <= 0 || length > 2000000)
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

                graph.QuantumStarted += read;
                try
                {
                    input.Start();
                    graph.Start();
                    if (await Task.WhenAny(done.Task, Task.Delay(3500)).ConfigureAwait(false) != done.Task)
                        throw new TimeoutException("O efeito demorou demais para carregar.");
                    await done.Task.ConfigureAwait(false);
                }
                finally
                {
                    graph.QuantumStarted -= read;
                    graph.Stop();
                }
                return samples;
            }
        }
    }
}

sealed class SoundBus : IDisposable
{
    const int MaxVoices = 6;
    const int MaxBytes = 192 * 1024 * 1024;
    const float Gain = 0.25f;

    sealed class Clip
    {
        public readonly float[] Samples;
        public readonly int Offset;
        public readonly int FirstSignal;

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

    struct Voice
    {
        public Clip Source;
        public int Position;
    }

    // O callback do dispositivo só usa 'sync'. Nunca espera pelo início ou fim do AudioGraph.
    readonly object lifecycle = new object();
    readonly object sync = new object();
    readonly Dictionary<string, Clip> cache = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
    readonly Voice[] voices = new Voice[MaxVoices];
    readonly Random random = new Random();
    float[] mix = new float[4096];
    int count, bytes, nextPath;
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

    public async Task Warm(Catalog book, bool testOnly = false)
    {
        lock (lifecycle)
        {
            if (closed) return;
            if (preparing) throw new InvalidOperationException("Esta saída de áudio já foi configurada.");
            preparing = true;
            muted = testOnly;
        }

        var paths = new List<string>();
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cue in book.All)
            foreach (var path in cue.Paths)
                if (unique.Add(path)) paths.Add(path);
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

            int workers = Math.Min(4, Math.Max(1, Environment.ProcessorCount / 2));
            var jobs = new Task[workers];
            for (int i = 0; i < workers; i++)
                jobs[i] = Load(paths);
            await Task.WhenAll(jobs).ConfigureAwait(false);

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
                var clip = new Clip(await Pcm.Decode(paths[i]).ConfigureAwait(false));
                int size = clip.Samples.Length * sizeof(float);
                lock (sync)
                {
                    if (closed) return;
                    if (bytes + size > MaxBytes) continue;
                    cache.Add(paths[i], clip);
                    bytes += size;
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

            if (count == MaxVoices)
            {
                Array.Copy(voices, 1, voices, 0, MaxVoices - 1);
                count--;
            }
            voices[count++] = new Voice { Source = clip, Position = clip.Offset };
            signalTick = 0;
            return true;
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
            Stop();
            if (feed != null) feed.QuantumStarted -= Mix;
            if (graph != null) graph.UnrecoverableErrorOccurred -= DeviceError;
            Release(feed);
            Release(sink);
            Release(graph);
            lock (sync)
            {
                cache.Clear();
                bytes = 0;
            }
        }
    }
}
