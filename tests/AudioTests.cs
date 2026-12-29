using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

static class AudioTests
{
    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    // Mede o primeiro bloco com sinal no mixer, antes de silenciar a saída de teste.
    // O tempo de reprodução na caixa de som ou no fone fica fora desta medição.
    static double Measure(SoundBus bus, Cue cue, int variant)
    {
        long start = Stopwatch.GetTimestamp();
        Check(bus.Play(cue, variant), "Não foi possível tocar " + cue.Words + ". " + bus.Error);
        long tick;
        while ((tick = bus.SignalTick) == 0)
        {
            if (!bus.Fast || Stopwatch.GetTimestamp() - start > Stopwatch.Frequency)
                throw new TimeoutException("O mixer não recebeu sinal para " + cue.Words + ". " + bus.Error);
            Thread.Sleep(1);
        }
        Check(tick >= start, "O mixer devolveu a marca de tempo de outra reprodução.");
        return (tick - start) * 1000d / Stopwatch.Frequency;
    }

    public static void Run(Catalog book)
    {
        Check(book.All.Count > 0, "O catálogo não contém magias para o teste.");
        var first = book.All[0];
        var times = new List<double>();
        using (var bus = new SoundBus())
        {
            var watch = Stopwatch.StartNew();
            bus.Warm(book, true).GetAwaiter().GetResult();
            Console.WriteLine("Áudio em modo silencioso. {0}/{1} efeitos em {2} ms, {3:F1} MiB, bloco de {4} amostras.",
                bus.Cached, bus.Total, watch.ElapsedMilliseconds, bus.MemoryMB, bus.Period);
            Check(bus.Fast && bus.Period > 0, "Falha na preparação do áudio. " + bus.Error);
            Check(bus.Cached == bus.Total, "O Windows não conseguiu decodificar todos os efeitos.");
            Check(!bus.Play(first), "O áudio iniciou antes de clicar em Iniciar.");

            bus.Start();
            foreach (var cue in book.All)
            {
                Check(bus.HasSound(cue), "Efeito ausente para " + cue.Words + ".");
                for (int i = 0; i < cue.Paths.Length; i++)
                {
                    bus.Clear();
                    times.Add(Measure(bus, cue, i));
                }
            }
            times.Sort();
            Console.WriteLine("Do pedido ao primeiro bloco com sinal, em {0} variantes. Mediana {1:F2} ms, p95 {2:F2} ms, máximo {3:F2} ms.",
                times.Count, times[times.Count / 2], times[(int)(times.Count * .95)], times[times.Count - 1]);

            // A primeira variante não existe na memória. A segunda deve funcionar sem ler o disco.
            var partial = new Cue { Words = first.Words, Paths = new[] { "", first.Paths[0] } };
            Check(bus.HasSound(partial) && !bus.Play(partial, 0), "Falha ao validar a variante ausente.");
            for (int i = 0; i < 12; i++)
                Check(bus.Play(partial), "Falha ao sobrepor efeitos ou selecionar uma variante válida.");
            bus.Stop();
            Check(bus.SignalTick == 0 && !bus.Play(first), "O áudio não parou.");
            bus.Start();
            Measure(bus, first, 0);
        }

        // Fechar a janela enquanto ainda há efeitos em preparação deve liberar o cache.
        var closing = new SoundBus();
        var loading = closing.Warm(book, true);
        closing.Dispose();
        loading.GetAwaiter().GetResult();
        Check(!closing.Fast && closing.Cached == 0 && !closing.Play(first), "O áudio voltou após o fechamento.");
        Console.WriteLine("Testes de sobreposição, parada, reinício e fechamento concluídos.");
    }
}
