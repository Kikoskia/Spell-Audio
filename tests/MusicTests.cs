using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

// Os métodos de inspeção e avanço só entram no executável dos testes.
sealed partial class Music
{
    internal int CheckTrack(bool advance)
    {
        lock (sync)
        {
            if (!Playing || current == null || !current.Ready) return 0;
            if (!muted || !current.Player.IsMuted || current.Player.Volume != 0 ||
                current.Player.CommandManager.IsEnabled)
                throw new InvalidOperationException("A faixa de teste precisa ficar muda e sem controles de mídia.");
            var session = current.Player.PlaybackSession;
            if (session.Position.TotalMilliseconds <= 0) return 0;
            if (advance && session.NaturalDuration.TotalMilliseconds > 200)
                session.Position = session.NaturalDuration - TimeSpan.FromMilliseconds(120);
            return index;
        }
    }

    internal void CheckOrder()
    {
        if (paths.Length == 0) return;
        string last = null;
        for (int pass = 0; pass < 4; pass++)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < paths.Length; i++)
            {
                string next = NextPath();
                if (!seen.Add(next) || (next == last && paths.Length > 1))
                    throw new InvalidOperationException("O embaralhamento repetiu uma faixa.");
                last = next;
            }
        }
    }
}

static class MusicTests
{
    static void Wait(Music music, int index)
    {
        var clock = Stopwatch.StartNew();
        while (music.CheckTrack(false) != index)
        {
            if (music.Error.Length > 0) throw new InvalidOperationException(music.Error);
            if (clock.ElapsedMilliseconds >= 10000)
                throw new TimeoutException("A faixa " + index + " não iniciou no prazo.");
            Thread.Sleep(15);
        }
    }

    static void Quiet(Music music)
    {
        if (music.Playing) throw new InvalidOperationException("A música deveria estar pausada.");
    }

    public static void Run(string[] paths)
    {
        if (paths.Length == 0) throw new InvalidOperationException("Nenhuma música local para o teste.");
        using (var music = new Music(paths, true))
        {
            music.CheckOrder();
            Quiet(music);
            music.Start();
            music.Stop();
            Thread.Sleep(150);
            Quiet(music);
            music.Start();
            Wait(music, 1);
            music.Stop();
            Quiet(music);
            music.Start();
            Wait(music, 1);
            for (int i = 2; i <= paths.Length; i++)
            {
                music.CheckTrack(true);
                Wait(music, i);
            }
            music.Stop();
            Quiet(music);
        }

        var closing = new Music(paths, true);
        closing.Start();
        closing.Dispose();
        closing.Start();
        Thread.Sleep(150);
        Quiet(closing);
        Console.WriteLine("Música em modo silencioso. {0} faixas, pausa, retomada, ordem e encerramento conferidos.", paths.Length);
    }
}
