using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

// A instrumentação do cache só entra na compilação dos testes.
sealed partial class SoundBus
{
    internal static void CheckEviction()
    {
        using (var bus = new SoundBus())
        {
            // Simula o cache quase cheio sem reservar todo o orçamento.
            bus.bytes = bus.budget - 2 * sizeof(short);
            bus.Remember("fixo", new Clip(new[] { 1f }), true);
            bus.Remember("antigo", new Clip(new[] { 1f }));
            bus.Remember("novo", new Clip(new[] { 1f }));
            if (bus.bytes != bus.budget || !bus.cache.ContainsKey("fixo") ||
                !bus.cache.ContainsKey("novo") || bus.cache.ContainsKey("antigo"))
                throw new InvalidOperationException("A rotação do cache não preservou os efeitos fixos.");
        }
        using (var bus = new SoundBus())
        {
            bus.Remember("antigo", new Clip(new[] { .25f, .25f }));
            bus.Remember("novo", new Clip(new[] { .5f, .5f }));
            bus.ready = bus.running = true;
            if (!bus.Play(new Cue { Id = 1105, Paths = new[] { "antigo" } }) ||
                bus.recent.Last.Value != "antigo")
                throw new InvalidOperationException("O uso de uma magia não atualizou a ordem do cache.");
            bus.running = false;
        }
    }

    internal bool FullBudget { get { return budget == MaxBytes; } }

    internal static void CheckChannels()
    {
        if (GroupOf(2771, false) != 3 || GroupOf(2815, false) != 1 || GroupOf(102, false) != 1)
            throw new InvalidOperationException("Um aviso ou efeito de criatura caiu no grupo errado.");
        using (var bus = new SoundBus())
        {
            var clip = new Clip(new[] { .9f, -.9f });
            foreach (var id in new[] { 1080, 2617, -334, 2772 })
                for (int i = 0; i < 45; i++) bus.Queue(clip, 0, id, i == 44 ? 1 : -1);
            if (bus.count != 40) throw new InvalidOperationException("Faltam vozes no mixer.");
            for (int group = 0; group < Capacity.Length; group++)
            {
                var voices = bus.voices.Where(v => v.Group == group).ToList();
                if (voices.Count != Capacity[group] || voices.Last().Left != 0 || voices.First().Right != 0)
                    throw new InvalidOperationException("Falha na reserva ou no balanço do grupo " + group + ".");
            }
            bus.Queue(clip, 0, 3, 0);
            if (bus.voices.Any(v => v.Group == 0 && v.Priority < Importance(1080)))
                throw new InvalidOperationException("Um efeito fraco interrompeu uma magia prioritária.");
            bus.Queue(clip, 0, 2008, 0);
            if (bus.voices.Last().Priority != Importance(2008) || bus.voices.Last().Left != bus.voices.Last().Right)
                throw new InvalidOperationException("A prioridade ou o centro do som não foi respeitado.");
            if (Limit(.5f) != .5f || Limit(2) >= 1 || Limit(-2) <= -1 || Limit(2) != -Limit(-2))
                throw new InvalidOperationException("Falha no limitador de picos.");
        }
        Console.WriteLine("Mixer conferido com 24 vozes de combate, 8 de criaturas, 4 de ambiente e 4 de avisos.");
    }

    internal void WaitForDecoders()
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 12000)
        {
            lock (sync) if (loading.Count == 0 && saving == 0) return;
            Thread.Sleep(10);
        }
        throw new TimeoutException("A fila de efeitos não terminou.");
    }

    internal void CheckVariant(Cue hot, Cue cold)
    {
        lock (sync)
        {
            var mixed = new Cue { Paths = new[] { cold.Paths[0], hot.Paths[0] } };
            var request = new Request { Path = cold.Paths[0] };
            loading.Add(request.Path, request);
            for (int i = 0; i < 12; i++)
            {
                Clear();
                if (!PlayEffect(mixed) || count != 1 || voices[0].Source != cache[hot.Paths[0]])
                    throw new InvalidOperationException("A variante pronta deveria tocar sem esperar a pré-carga.");
            }
            if (request.Deadline != 0)
                throw new InvalidOperationException("A pré-carga dispararia o mesmo efeito duas vezes.");

            Clear();
            if (!PlayEffect(cold) || loading.Count != 1 || request.Deadline == 0)
                throw new InvalidOperationException("O pedido não aproveitou a pré-carga.");
            request.Deadline = Stopwatch.GetTimestamp() - 1;
            if (!PlayEffect(cold) || request.Deadline <= Stopwatch.GetTimestamp() || loading.Count != 1)
                throw new InvalidOperationException("Um pedido vencido bloqueou uma nova ocorrência.");
            Clear();
            if (!PlayEffect(cold) || loading.Count != 1 || request.Generation != generation)
                throw new InvalidOperationException("A sessão nova não conseguiu reutilizar a decodificação.");
            Clear();
            loading.Remove(request.Path);
        }
    }

    internal void CheckLimits(Cue[] cues)
    {
        lock (sync)
        {
            // O bloqueio mantém as conclusões pendentes até verificarmos a fila.
            if (!PlayEffect(cues[0]) || !PlayEffect(cues[0]) || loading.Count != 1)
                throw new InvalidOperationException("A mesma variante abriu dois decodificadores.");
            for (int i = 1; i < MaxDecoders; i++)
                if (!PlayEffect(cues[i])) throw new InvalidOperationException("Fila menor que o esperado.");
            if (PlayEffect(cues[MaxDecoders]) || loading.Count != MaxDecoders)
                throw new InvalidOperationException("O limite de decodificadores foi excedido.");
            Clear();
        }
    }
}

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

    static void OnDemand(SoundBus bus, Catalog book)
    {
        bus.Clear();
        int longEvents = book.Effects.Values.Count(bus.StreamInstead);
        foreach (var cue in book.Effects.Values.Where(bus.StreamInstead))
            Check(!bus.PlayEffect(cue), "Um efeito longo entrou no mixer de efeitos curtos.");
        var cold = book.Effects.Values.OrderBy(c => c.Id)
            .Where(c => !bus.StreamInstead(c))
            .SelectMany(c => c.Paths)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => new Cue { Paths = new[] { p } })
            .Where(c => !bus.HasSound(c)).Take(7).ToArray();
        Check(cold.Length >= 7, "O teste precisa de sete efeitos curtos fora do cache inicial.");

        var watch = Stopwatch.StartNew();
        Check(bus.PlayEffect(cold[0]), "O pedido de efeito sob demanda foi recusado.");
        bus.WaitForDecoders();
        while (bus.SignalTick == 0 && watch.ElapsedMilliseconds < 1100) Thread.Sleep(1);
        Check(bus.HasSound(cold[0]), "A decodificação sob demanda não terminou.");
        Check(bus.SignalTick > 0 || watch.ElapsedMilliseconds >= 1000, "Não houve sinal no mixer.");
        Console.WriteLine("Pedido sem cache em {0} ms ({1}). {2} eventos longos ainda disponíveis por fluxo.",
            watch.ElapsedMilliseconds, bus.SignalTick > 0 ? "com sinal" : "descartado por atraso", longEvents);
        bus.Clear();
        Check(bus.PlayEffect(cold[0]), "A variante em cache não foi aceita.");
        watch.Restart();
        while (bus.SignalTick == 0 && watch.ElapsedMilliseconds < 1000) Thread.Sleep(1);
        Check(bus.SignalTick != 0, "O efeito já preparado não entrou no mixer.");
        bus.Clear();

        bus.CheckVariant(cold[0], cold[1]);
        bus.CheckLimits(cold.Skip(1).ToArray());
        bus.WaitForDecoders();
        Thread.Sleep(60);
        Check(bus.SignalTick == 0, "Um efeito foi disparado depois de limpar a fila.");
        Check(bus.PlayEffect(cold[6]), "Falha ao iniciar o último pedido.");
        bus.Stop();
        Check(!bus.PlayEffect(cold[0]), "O mixer aceitou um efeito após a parada.");
        bus.Start();
        bus.WaitForDecoders();
        Thread.Sleep(60);
        Check(bus.SignalTick == 0, "Um pedido antigo tocou depois de reiniciar.");
    }

    // Teste opcional. Aguarda toda a preparação em vez de medir só a etapa inicial.
    public static void FullCache(Catalog book)
    {
        using (var bus = new SoundBus())
        {
            var watch = Stopwatch.StartNew();
            bus.Warm(book, true).GetAwaiter().GetResult();
            Check(bus.Fast, bus.Error);
            Console.WriteLine("Etapa inicial em {0} ms. {1}", watch.ElapsedMilliseconds, bus.CacheStatus);
            bus.PrepareCombat(book);
            while (!bus.Completion.Wait(15000))
            {
                Console.WriteLine(bus.CacheStatus);
                Check(watch.Elapsed.TotalMinutes < 30, "A preparação excedeu o tempo do teste.");
            }
            Console.WriteLine("Fim da preparação em {0} ms. {1}", watch.ElapsedMilliseconds, bus.CacheStatus);
            var paths = book.LocalClips.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            int ready = 0;
            bus.Start();
            foreach (string path in paths)
            {
                var cue = new Cue { Paths = new[] { path } };
                if (!bus.HasSound(cue)) continue;
                bus.Clear();
                Check(!bus.StreamInstead(cue) && bus.Effect(-1, cue.Paths, 0),
                    "Um efeito em memória pediu um player auxiliar.");
                ready++;
            }
            Check(ready == bus.Cached, "A contagem de arquivos não corresponde ao cache.");
            if (bus.FullBudget)
                Check(ready == paths.Length, "A carga integral não cobriu todos os efeitos locais.");
            Console.WriteLine("Arquivos disponíveis diretamente no mixer. {0}/{1}.", ready, paths.Length);
        }
    }

    public static void Run(Catalog book)
    {
        SoundBus.CheckEviction();
        SoundBus.CheckChannels();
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
            Check(book.All.All(bus.HasSound), "A preparação inicial não cobriu todas as magias.");
            int prepared = bus.Cached;
            bus.PrepareVariants().GetAwaiter().GetResult();
            Console.WriteLine("Magias prontas ao iniciar. {0} arquivos na primeira etapa e {1} com as variações.",
                prepared, bus.Cached);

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
            OnDemand(bus, book);
            bus.PrepareCombat(book);
            bus.PrepareCombat(book);
            bus.Dispose();
            bus.WaitForDecoders();
            Check(!bus.Fast && bus.Cached == 0 && !bus.PlayEffect(first),
                "A pré-carga gravou efeitos depois do fechamento.");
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
