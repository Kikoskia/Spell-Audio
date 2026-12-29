using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

// No máximo dois players por lista. A faixa ativa e sua substituta podem
// coexistir durante uma transição. Uma mudança de contexto invalida a carga antiga.
sealed partial class Music : IDisposable
{
    const double FadeMs = 1200;
    const double Volume = .12;
    readonly object sync = new object();
    readonly CancellationTokenSource shutdown = new CancellationTokenSource();
    readonly Random random = new Random();
    readonly string[] paths, original;
    readonly bool muted, once;
    readonly Timer clock;
    readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    int index, revision, sequence, context = -1;
    long fadeStart;
    string last;
    bool requested, loading, closed;
    Track current, previous;

    public volatile string Error = "";
    public volatile bool Playing;

    public Music(string[] paths, bool muted = false, bool once = false)
    {
        original = paths == null ? new string[0] : (string[])paths.Clone();
        this.paths = original.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        this.muted = muted;
        this.once = once;
        index = this.paths.Length;
        clock = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);
    }

    // O índice é sempre o da lista de músicas original, antes do embaralhamento.
    // Selecionar uma faixa com o monitor parado não inicia a reprodução.
    public void SetContext(int index)
    {
        lock (sync)
        {
            if (closed || once) return;
            if (index < 0 || index >= original.Length) index = -1;
            if (context == index) return;
            context = index;
            revision++;
            ClosePrevious();
            if (!requested || paths.Length == 0) return;
            if (current != null && index >= 0 && current.Path == original[index])
            {
                current.Context = index;
                if (!Playing) Play(current, 1);
                return;
            }
            Next();
        }
    }

    public void Start()
    {
        lock (sync)
        {
            if (closed || requested || paths.Length == 0) return;
            requested = true;
            if (failed.Count == paths.Length) failed.Clear();
            Error = "";
            clock.Change(40, 40);
            if (current != null && current.Context == context && !current.Ended.Task.IsCompleted)
                Play(current, 1);
            else Next();
        }
    }

    public void Stop()
    {
        lock (sync)
        {
            if (closed) return;
            requested = Playing = false;
            revision++;
            clock.Change(Timeout.Infinite, Timeout.Infinite);
            ClosePrevious();
            if (current == null) return;
            try
            {
                current.Player.IsMuted = true;
                current.Player.Pause();
            }
            catch (Exception) { Finish(false); }
        }
    }

    void Play(Track track, double level)
    {
        if (closed || !requested || track.Ended.Task.IsCompleted) return;
        try
        {
            track.Player.Volume = muted ? 0 : Volume * level;
            track.Player.IsMuted = muted;
            track.Player.Play();
            Playing = true;
        }
        catch (Exception) { Finish(false); }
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
        if (closed || !requested || loading || previous != null) return;
        if (failed.Count == paths.Length)
        {
            Error = once ? "Não foi possível tocar o efeito selecionado." :
                "Não foi possível tocar as músicas. Confira o suporte a Ogg Vorbis no Windows.";
            requested = Playing = false;
            clock.Change(Timeout.Infinite, Timeout.Infinite);
            // A próxima faixa pode ter falhado antes de a anterior chegar ao fim.
            // Nesse caso também encerramos qualquer áudio ainda ativo.
            ClosePrevious();
            if (current != null) current.Dispose();
            current = null;
            return;
        }
        string path;
        if (context >= 0 && !failed.Contains(original[context])) path = original[context];
        else do { path = NextPath(); } while (failed.Contains(path));
        loading = true;
        var track = new Track { Path = path, Context = context };
        int ticket = revision;
        var cancellation = shutdown.Token;
        Task.Run(() => Load(track, ticket, cancellation));
    }

    async Task Load(Track track, int ticket, CancellationToken cancellation)
    {
        try
        {
            await track.Read(track.Path, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            lock (sync)
            {
                if (closed || ticket != revision) return;
            }
            track.Prepare(muted);
            using (cancellation.Register(() => track.Opened.TrySetCanceled()))
            {
                var ready = await Task.WhenAny(track.Opened.Task, track.Ended.Task, Task.Delay(8000))
                    .ConfigureAwait(false);
                track.Ready = ready == track.Opened.Task && !track.Opened.Task.IsCanceled &&
                              !track.Ended.Task.IsCompleted;
            }
        }
        catch (Exception) { track.Ready = false; }
        finally
        {
            lock (sync)
            {
                loading = false;
                if (closed || ticket != revision || !requested || !track.Ready)
                {
                    track.Dispose();
                    if (!closed && ticket == revision && !track.Ready) failed.Add(track.Path);
                    if (!closed && requested &&
                        (current == null || current.Context != context || !Playing)) Next();
                }
                else
                {
                    previous = current;
                    if (!Playing || (previous != null && previous.Ended.Task.IsCompleted))
                        ClosePrevious();
                    track.Ordinal = ++sequence;
                    current = track;
                    fadeStart = Stopwatch.GetTimestamp();
                    Play(track, previous == null ? 1 : 0);
                }
            }
        }
    }

    // A troca é iniciada na mudança de contexto ou perto do final da faixa.
    // A versão sem som segue o mesmo relógio e mantém os dois players mudos.
    void Tick(object unused)
    {
        lock (sync)
        {
            if (closed || !requested || current == null) return;
            try
            {
                if (current.Ended.Task.IsCompleted)
                {
                    Finish(current.Ended.Task.Result);
                    return;
                }
                if (previous != null)
                {
                    double ms = (Stopwatch.GetTimestamp() - fadeStart) * 1000d / Stopwatch.Frequency;
                    double t = Math.Min(1, ms / FadeMs);
                    if (t >= 1 || previous.Ended.Task.IsCompleted) ClosePrevious();
                    else
                    {
                        if (!muted)
                        {
                            current.Player.Volume = t * Volume;
                            previous.Player.Volume = (1 - t) * Volume;
                        }
                        return;
                    }
                }
                if (once || loading || !Playing) return;
                var session = current.Player.PlaybackSession;
                var duration = session.NaturalDuration.TotalMilliseconds;
                if (duration > 2 * FadeMs && duration - session.Position.TotalMilliseconds <= FadeMs + 650)
                    Next();
            }
            catch (Exception) { Finish(false); }
        }
    }

    void ClosePrevious()
    {
        if (previous == null) return;
        previous.Dispose();
        previous = null;
        if (current != null && Playing && !closed && !muted)
        {
            try { current.Player.Volume = Volume; }
            catch (Exception) { current.Ended.TrySetResult(false); }
        }
    }

    void Finish(bool success)
    {
        if (current == null) return;
        Playing = false;
        ClosePrevious();
        if (!success) failed.Add(current.Path);
        current.Dispose();
        current = null;
        if (once)
        {
            requested = false;
            clock.Change(Timeout.Infinite, Timeout.Infinite);
            if (!closed && !success) Error = "Não foi possível tocar o efeito selecionado.";
            return;
        }
        Next();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (closed) return;
            closed = true;
            requested = Playing = false;
            clock.Dispose();
            shutdown.Cancel();
            shutdown.Dispose();
            ClosePrevious();
            if (current != null) current.Dispose();
            current = null;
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
        public string Path;
        public int Context;
        public int Ordinal;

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
