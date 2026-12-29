using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

sealed partial class SoundBus
{
    static void CheckDisk(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    // Sem Tibia ou áudio real. Exercita o formato, a recuperação e os limites.
    internal static void CheckDiskFormat(string root)
    {
        var progress = new Pcm.DecodeProgress(4000000);
        CheckDisk(!progress.Expired(1000, 0) && !progress.Expired(2000, 2048) &&
            !progress.Expired(3000, 2048) && progress.Expired(4000, 2048),
            "O controle de espera não distinguiu progresso de uma parada do decodificador.");
        CheckDisk(new Pcm.DecodeProgress(1024).Expired(2000, 0) &&
            new Pcm.DecodeProgress(1024).Expired(9000, 512) && new Pcm.DecodeProgress(4000000).Expired(50000, 512),
            "O decodificador ultrapassou o limite de espera.");
        const int millisecond = Pcm.Rate * Pcm.Channels / 1000;
        var pcm = Enumerable.Repeat(.1f, 20 * millisecond).ToArray();
        Array.Clear(pcm, 4 * millisecond, millisecond - 1);
        CheckDisk(Pcm.Decoder.BlankBlocks(pcm).Count == 0, "Amostra com sinal marcada como vazia.");
        Array.Clear(pcm, 4 * millisecond, 2 * millisecond);
        Array.Clear(pcm, 19 * millisecond, millisecond);
        CheckDisk(Pcm.Decoder.BlankBlocks(pcm).SequenceEqual(new[] { 4 * millisecond, 5 * millisecond, 19 * millisecond }),
            "Falha ao detectar lacunas curtas ou silêncio no fim de um efeito.");
        var source = new byte[] { 79, 103, 103, 83, 0, 1 };
        var changed = (byte[])source.Clone();
        changed[5]++;
        var values = new float[16000];
        values[12345] = -.25f;
        values[12346] = 1;
        values[12347] = -1;
        var original = new Clip(values);
        var first = new LocalCache(root);
        byte[] key, other;
        CheckDisk(first.Read(source, out key) == null && key != null, "Falha ao abrir cache novo.");
        first.Save(key, original);
        CheckDisk(first.Saved == 1 && !first.Limited, "Falha ao gravar o efeito na pasta temporária.");
        var folder = Path.Combine(root, "SpellAudio", "cache-v1");
        string entry = Directory.GetFiles(folder, "*.sac").Single();
        byte[] good = File.ReadAllBytes(entry);
        var again = new LocalCache(root);
        var hit = again.Read(source, out key);
        CheckDisk(hit != null && hit.FirstSignal == original.FirstSignal && hit.Offset == original.Offset &&
            hit.Samples.SequenceEqual(original.Samples), "A segunda leitura alterou o PCM ou o início do som.");
        CheckDisk(again.Read(changed, out other) == null && !key.SequenceEqual(other),
            "Alteração de mesmo tamanho não invalidou a entrada.");
        string second;
        using (var decoder = new Pcm.Decoder())
        {
            var buffer = decoder.Scratch(200000);
            var small = new Clip(new[] { .25f, -.25f });
            again.Save(other, small, decoder);
            second = Directory.GetFiles(folder, "*.sac").Single(s => s != entry);
            CheckDisk(new FileInfo(second).Length == 40 + 4 + 32 && decoder.Scratch(2048) == buffer &&
                again.Read(source, out key, decoder).Samples.SequenceEqual(original.Samples) &&
                again.Read(changed, out other, decoder).Samples.SequenceEqual(small.Samples),
                "A reutilização do buffer alterou o tamanho ou o conteúdo do cache.");
        }
        File.WriteAllBytes(second, good);
        CheckDisk(again.Read(changed, out other) == null, "Som trocado entre duas chaves.");
        foreach (int pos in new[] { 0, 4, 8, 42, good.Length - 1 })
        {
            var bad = (byte[])good.Clone();
            bad[pos] ^= 1;
            File.WriteAllBytes(entry, bad);
            CheckDisk(again.Read(source, out key) == null, "O cache aceitou conteúdo adulterado.");
        }
        File.WriteAllBytes(entry, good.Take(43).ToArray());
        CheckDisk(again.Read(source, out key) == null, "Entrada truncada aceita.");
        again.Save(key, original);
        CheckDisk(again.Read(source, out key) != null && File.ReadAllBytes(entry).SequenceEqual(good),
            "Falha na substituição de entrada danificada.");
        File.WriteAllBytes(entry + ".part", good.Take(50).ToArray());
        CheckDisk(new LocalCache(root).Read(source, out key) != null, "Gravação interrompida ocultou entrada válida.");
        string unavailable = Path.Combine(root, "bloqueado");
        File.WriteAllText(unavailable, "teste");
        var inactive = new LocalCache(unavailable);
        CheckDisk(inactive.Limited && inactive.Read(source, out key) == null && key == null,
            "Falha ao recuar para o modo em memória.");
        using (var bus = new SoundBus())
        {
            bus.disk = first;
            bool refused = false;
            try
            {
                using (var decoder = new Pcm.Decoder())
                    bus.GetClip(Path.Combine(root, "ausente.ogg"), CancellationToken.None, decoder).GetAwaiter().GetResult();
            }
            catch (IOException) { refused = true; }
            CheckDisk(refused, "O arquivo de origem deve estar presente.");
        }
    }

    // Valida a reprodução dos mesmos dados em duas instâncias de áudio independentes.
    internal static async Task ReopenCache(Catalog book, string root)
    {
        int saved = 0;
        for (int run = 1; run <= 2; run++)
        {
            using (var bus = new SoundBus(root))
            {
                var clock = Stopwatch.StartNew();
                await bus.Warm(book, true);
                CheckDisk(bus.Fast, bus.Error);
                Console.WriteLine("Rodada {0}. Iniciar liberado em {1} ms. {2}", run, clock.ElapsedMilliseconds, bus.CacheStatus);
                bus.PrepareCombat(book);
                while (!bus.Completion.Wait(15000))
                {
                    Console.WriteLine(bus.CacheStatus);
                    CheckDisk(clock.Elapsed.TotalMinutes < 30, "Pré-carga excedeu o tempo de teste.");
                }
                Console.WriteLine("Fim em {0} ms. {1}", clock.ElapsedMilliseconds, bus.CacheStatus);
                CheckDisk(book.All.All(bus.HasSound), "Faltam efeitos prioritários.");
                if (run == 1)
                {
                    saved = bus.Written;
                    CheckDisk(saved > 0 && !bus.disk.Limited, "Não foi possível gravar as entradas de teste.");
                }
                else
                {
                    CheckDisk(bus.Restored >= Math.Min(saved, bus.Total), "A segunda rodada não reaproveitou a carga inicial.");
                    if (saved == bus.available && bus.FullBudget)
                        CheckDisk(bus.Restored == saved && bus.Written == 0 && bus.Cached == saved,
                            "Uma entrada intacta foi decodificada de novo.");
                    bus.Start();
                    foreach (var file in book.LocalClips.Values.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var paths = new[] { file };
                        if (!bus.HasSound(new Cue { Paths = paths })) continue;
                        bus.Clear();
                        CheckDisk(bus.Effect(-1, paths, 0), "Efeito restaurado fora do mixer.");
                    }
                }
            }
        }
    }
}

static class LocalCacheTests
{
    public static void Run(Catalog book = null)
    {
        // Reserve espaço para o nome da entrada em instalações com TEMP longo.
        var temp = Path.Combine(Path.GetTempPath(), "SA-" + Guid.NewGuid().ToString("N").Substring(0, 20));
        if (Directory.Exists(temp)) throw new IOException("A pasta de teste já existe.");
        Directory.CreateDirectory(temp);
        try
        {
            if (book == null) SoundBus.CheckDiskFormat(temp);
            else Task.Run(() => SoundBus.ReopenCache(book, temp)).GetAwaiter().GetResult();
        }
        finally { Directory.Delete(temp, true); }
    }
}
