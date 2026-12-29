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
            return current.Ordinal;
        }
    }

    internal bool AtContext(int expected, bool overlap)
    {
        lock (sync)
        {
            if (!Playing || current == null || current.Context != expected ||
                (expected >= 0 && current.Path != original[expected])) return false;
            if (!muted || !current.Player.IsMuted || current.Player.Volume != 0)
                throw new InvalidOperationException("A faixa de teste saiu do modo silencioso.");
            if (previous != null && (!previous.Player.IsMuted || previous.Player.Volume != 0))
                throw new InvalidOperationException("A faixa anterior deveria estar muda.");
            return (previous != null) == overlap;
        }
    }

    internal bool Finished()
    {
        lock (sync) return !requested && !Playing && current == null && !loading;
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

    static void Context(Music music, int index, bool overlap)
    {
        var clock = Stopwatch.StartNew();
        while (!music.AtContext(index, overlap))
        {
            if (clock.ElapsedMilliseconds > 12000 || music.Error.Length != 0)
                throw new InvalidOperationException("Falha na troca da trilha " + index + ". " + music.Error);
            Thread.Sleep(20);
        }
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

        if (paths.Length >= 2)
        {
            using (var music = new Music(paths, true))
            {
                music.SetContext(0);
                Quiet(music);
                music.Start();
                Context(music, 0, false);
                music.SetContext(1);
                Context(music, 1, true);
                Context(music, 1, false);
                music.SetContext(0);
                music.SetContext(1);
                music.SetContext(-1);
                Context(music, -1, true);
                music.Stop();
                Quiet(music);
                music.SetContext(0);
                Quiet(music);
                music.Start();
                Context(music, 0, false);
            }
            Console.WriteLine("Contexto, troca rápida, transição entre duas faixas e pausa conferidos.");
        }
        // Efeitos longos usam o mesmo player, mas a reprodução termina sem reiniciar.
        using (var effect = new Music(new[] { paths[0] }, true, true))
        {
            effect.Start();
            Wait(effect, 1);
            effect.CheckTrack(true);
            var clock = Stopwatch.StartNew();
            while (!effect.Finished() && clock.ElapsedMilliseconds < 5000) Thread.Sleep(15);
            if (!effect.Finished() || effect.Error.Length != 0)
                throw new InvalidOperationException("O efeito longo não terminou corretamente.");
        }

        // Caminho vazio falha localmente sem abrir arquivos nem iniciar outra faixa.
        using (var invalid = new Music(new[] { "" }, true))
        {
            invalid.Start();
            var clock = Stopwatch.StartNew();
            while (invalid.Error.Length == 0 && clock.ElapsedMilliseconds < 2000) Thread.Sleep(10);
            if (invalid.Error.Length == 0 || invalid.Playing)
                throw new InvalidOperationException("Uma lista inválida não foi sinalizada.");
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
