using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

// A lista contém só caminhos locais validados pelo catálogo. Mantemos uma faixa
// em memória por vez, inclusive ao pausar e retomar a mesma sessão.
sealed partial class Music : IDisposable
{
    readonly object sync = new object();
    readonly CancellationTokenSource shutdown = new CancellationTokenSource();
    readonly Random random = new Random();
    readonly string[] paths;
    readonly bool muted;
    readonly bool once;
    readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    int index;
    string last;
    bool requested, loading, closed;
    Track current;

    public volatile string Error = "";
    public volatile bool Playing;

    public Music(string[] paths, bool muted = false, bool once = false)
    {
        this.paths = (paths ?? new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        this.muted = muted;
        this.once = once;
        index = this.paths.Length;
    }

    public void Start()
    {
        lock (sync)
        {
            if (closed || requested || paths.Length == 0) return;
            requested = true;
            if (failed.Count == paths.Length) failed.Clear();
            Error = "";
            if (current == null) Next();
            else if (current.Ready) Play();
        }
    }

    public void Stop()
    {
        lock (sync)
        {
            requested = false;
            Playing = false;
            if (current == null || !current.Ready) return;
            try
            {
                current.Player.IsMuted = true;
                current.Player.Pause();
            }
            catch (Exception) { Finish(current, false); }
        }
    }

    // O monitor decide quando a música pode tocar. Um carregamento que terminou
    // após perder o foco deve ficar em silêncio até o próximo Start.
    void Play()
    {
        if (closed || !requested || Playing || current.Ended.Task.IsCompleted) return;
        try
        {
            current.Player.IsMuted = muted;
            current.Player.Play();
            Playing = true;
        }
        catch (Exception) { Finish(current, false); }
    }

    string NextPath()
    {
        if (index == paths.Length)
        {
            for (int i = paths.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                string swap = paths[i];
                paths[i] = paths[j];
                paths[j] = swap;
            }
            if (paths.Length > 1 && paths[0] == last)
            {
                paths[0] = paths[1];
                paths[1] = last;
            }
            index = 0;
        }
        last = paths[index++];
        return last;
    }

    void Next()
    {
        if (closed || !requested || loading || current != null) return;
        if (failed.Count == paths.Length)
        {
            Error = "Não foi possível tocar as músicas. Confira o suporte a Ogg Vorbis no Windows.";
            return;
        }
        string path;
        do { path = NextPath(); } while (failed.Contains(path));
        loading = true;
        var cancellation = shutdown.Token;
        Task.Run(() => Load(path, cancellation));
    }

    async Task Load(string path, CancellationToken cancellation)
    {
        lock (sync) if (closed) return;
        var track = new Track();
        try
        {
            // O Windows pode demorar para abrir a fonte. Não segure a trava
            // da interface enquanto o arquivo é lido ou o player é criado.
            await track.Read(path, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            track.Prepare(muted);
            lock (sync)
            {
                loading = false;
                if (closed) { track.Dispose(); return; }
                current = track;
            }

            var ready = await Task.WhenAny(track.Opened.Task, track.Ended.Task, Task.Delay(8000))
                .ConfigureAwait(false);
            lock (sync)
            {
                if (current != track) return;
                if (ready != track.Opened.Task || track.Ended.Task.IsCompleted)
                {
                    Finish(track, false);
                    return;
                }
                track.Ready = true;
                Play();
            }
            bool success = await track.Ended.Task.ConfigureAwait(false);
            lock (sync) Finish(track, success);
        }
        catch (Exception)
        {
            lock (sync)
            {
                if (current == track) Finish(track, false);
                else
                {
                    loading = false;
                    track.Dispose();
                    if (closed) return;
                    failed.Add(path);
                    Next();
                }
            }
        }
    }

    void Finish(Track track, bool success)
    {
        if (track != current) return;
        current = null;
        Playing = false;
        track.Dispose();
        if (once)
        {
            requested = false;
            if (!closed && !success) Error = "Não foi possível tocar o efeito selecionado.";
            return;
        }
        if (!success) failed.Add(last);
        Next();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (closed) return;
            closed = true;
            shutdown.Cancel();
            shutdown.Dispose();
            requested = Playing = false;
            if (current != null) Finish(current, false);
        }
    }

    sealed class Track : IDisposable
    {
        public readonly TaskCompletionSource<bool> Opened =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<bool> Ended =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public InMemoryRandomAccessStream Stream;
        public MediaPlayer Player;
        public MediaSource Source;
        public bool Ready;

        public void OnOpened(MediaPlayer sender, object args) { Opened.TrySetResult(true); }
        public void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) { Ended.TrySetResult(false); }
        public void OnEnded(MediaPlayer sender, object args) { Ended.TrySetResult(true); }

        public async Task Read(string path, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            using (var file = File.OpenRead(path))
            {
                long remaining = file.Length;
                if (remaining < 64 || remaining > 32 * 1024 * 1024)
                    throw new InvalidDataException("Tamanho de áudio fora do limite.");

                // Um único bloco reutilizável evita uma segunda cópia da faixa
                // inteira no heap gerenciado. A faixa continua só na memória.
                Stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(Stream))
                {
                    var block = new byte[64 * 1024];
                    bool first = true;
                    while (remaining > 0)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (remaining < block.Length) block = new byte[(int)remaining];
                        int offset = 0;
                        while (offset < block.Length)
                        {
                            int count = file.Read(block, offset, block.Length - offset);
                            if (count == 0) throw new EndOfStreamException();
                            offset += count;
                        }
                        if (first && (block[0] != 'O' || block[1] != 'g' || block[2] != 'g' || block[3] != 'S'))
                            throw new InvalidDataException("Áudio em formato inválido.");
                        first = false;
                        writer.WriteBytes(block);
                        remaining -= block.Length;
                        if (remaining == 0 || writer.UnstoredBufferLength >= 512 * 1024)
                            await Sight.WaitFor(writer.StoreAsync()).ConfigureAwait(false);
                    }
                    writer.DetachStream();
                }
                Stream.Seek(0);
            }
        }

        public void Prepare(bool muted)
        {
            Player = new MediaPlayer();
            Player.AutoPlay = false;
            Player.CommandManager.IsEnabled = false;
            Player.IsMuted = true;
            Player.Volume = muted ? 0 : 0.12;
            // As notificações nativas nunca esperam pelo bloqueio de controle.
            Player.MediaOpened += OnOpened;
            Player.MediaFailed += OnFailed;
            Player.MediaEnded += OnEnded;
            Source = MediaSource.CreateFromStream(Stream, "audio/ogg");
            Player.Source = Source;
        }

        public void Dispose()
        {
            Ended.TrySetResult(false);
            if (Player != null)
            {
                try
                {
                    Player.IsMuted = true;
                    Player.Pause();
                    Player.MediaOpened -= OnOpened;
                    Player.MediaFailed -= OnFailed;
                    Player.MediaEnded -= OnEnded;
                    Player.Source = null;
                }
                catch (Exception) { } // Dispositivo removido durante a reprodução.
                try { Player.Dispose(); } catch (Exception) { }
            }
            if (Source != null) try { Source.Dispose(); } catch (Exception) { }
            if (Stream != null) try { Stream.Dispose(); } catch (Exception) { }
        }
    }
}
