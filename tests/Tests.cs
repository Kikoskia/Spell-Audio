using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

static class Tests
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 0)
            {
                CatalogTests.Run();
                LocalCacheTests.Run();
                VisionTests.Run();
                HudTests.Run();
                EventTests.Run();
                SoundBus.CheckEviction();
                SessionTests();
                Console.WriteLine("Catálogo, reconhecimento e controle de sessão passaram nos testes locais.");
            }
            else if (args[0] == "catalogo" && args.Length <= 2)
            {
                var book = new Catalog(args.Length == 2 ? args[1] : Catalog.DefaultFolder());
                var ids = book.LocalClips.GroupBy(pair => pair.Value).ToDictionary(group => group.Key, group => group.First().Key);
                foreach (var pair in book.Effects.OrderBy(p => p.Key))
                    Console.WriteLine("Evento {0}  {1}  arquivos {2}", pair.Key, pair.Value.Words,
                        string.Join(", ", pair.Value.Paths.Select(path => ids[path])));
                Console.WriteLine("IDs de arquivos disponíveis para regras locais");
                Console.WriteLine(string.Join(", ", book.LocalClips.Keys.OrderBy(id => id)));
                Console.WriteLine("IDs de músicas");
                Console.WriteLine(string.Join(", ", Enumerable.Range(0, book.Music.Length).Select(book.TrackId)));
                Console.WriteLine("IDs de ambientes");
                Console.WriteLine(string.Join(", ", book.Ambients.Keys.OrderBy(id => id)));
            }
            else if ((args[0] == "audio" || args[0] == "musica" || args[0] == "cache" ||
                args[0] == "cachelocal") && args.Length <= 2)
            {
                var book = new Catalog(args.Length == 2 ? args[1] : Catalog.DefaultFolder());
                Console.WriteLine("{0} efeitos, {1} arquivos de som e {2} músicas.", book.Effects.Count, book.LocalClips.Count, book.Music.Length);
                if (args[0] == "musica") Task.Run(() => MusicTests.Run(book.Music)).GetAwaiter().GetResult();
                else if (args[0] == "cachelocal") LocalCacheTests.Run(book);
                else if (args[0] == "cache") Task.Run(() => AudioTests.FullCache(book)).GetAwaiter().GetResult();
                else Task.Run(() => AudioTests.Run(book)).GetAwaiter().GetResult();
            }
            else if (args[0] == "telas" && args.Length == 2) VisionTests.Samples(args[1]);
            else if (args[0] == "ocr" && args.Length == 1) Task.Run(() => SceneTests.Ocr()).GetAwaiter().GetResult();
            else if (args[0] == "tempo" && (args.Length == 2 || args.Length == 3))
                Replay.Run(new Catalog(args.Length == 3 ? args[2] : Catalog.DefaultFolder()), args[1]);
            else
                throw new ArgumentException("Use Testes.exe, Testes.exe ocr, Testes.exe [catalogo|audio|musica|cache|cachelocal] [Tibia], Testes.exe telas <pasta dos PNGs> ou Testes.exe tempo <pasta dos PNGs> [Tibia].");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Falha nos testes. " + ex.Message);
            return 1;
        }
    }

    static void SessionTests()
    {
        var gate = new CueFilter();
        var one = new Cue { Id = 1, Cooldown = 1 };
        var two = new Cue { Id = 2, Cooldown = 1 };
        if (!gate.Fresh(one, 0) || gate.Fresh(one, .2) || !gate.Fresh(two, .2) ||
            gate.Fresh(one, .8) || gate.Fresh(one, 1.1) || !gate.Fresh(one, 1.9))
            throw new Exception("O filtro de repetições falhou.");
        gate.Reset();
        if (!gate.Fresh(one, 2)) throw new Exception("A pausa manteve o filtro da sessão anterior.");
        if (CastMonitor.PollInterval(Size.Empty) != 40 || CastMonitor.PollInterval(new Size(400, 150)) != 4 ||
            CastMonitor.PollInterval(new Size(800, 400)) != 8 || CastMonitor.Timely(.451) ||
            !CastMonitor.Timely(.45) || CastMonitor.Timely(-.1))
            throw new Exception("Intervalos de leitura ou de validade incorretos.");
        var bands = new byte[20 * 12];
        for (int i = 0; i < bands.Length; i++) bands[i] = 1;
        if (CastMonitor.MoreLines(bands, 20, 12, 1)) throw new Exception("Uma linha gerou OCR extra.");
        Array.Clear(bands, 20 * 6, 20);
        if (!CastMonitor.MoreLines(bands, 20, 12, 1) || CastMonitor.MoreLines(bands, 20, 12, 2))
            throw new Exception("A seleção de linhas extras falhou.");
        var fast = new List<Cue> { new Cue { Id = 1105, Words = "exori gran" } };
        CastMonitor.MergeMatches(fast, new List<Cue> { fast[0], new Cue { Id = 1080, Words = "exori" },
            new Cue { Id = 1003, Words = "exura vita" } });
        if (!fast.Select(c => c.Id).SequenceEqual(new[] { 1105, 1003 }))
            throw new Exception("A leitura conjunta perdeu ou repetiu uma magia.");
        var bounds = new Rectangle(0, 0, 720, 480);
        using (var picker = new AreaPicker(bounds, false))
        {
            picker.Advance(Rectangle.Empty);
            if (picker.DialogResult != DialogResult.OK || !picker.LogArea.IsEmpty || !picker.Area.IsEmpty)
                throw new Exception("O app pediu o log sem OCR.");
        }
        using (var picker = new AreaPicker(bounds, true))
        {
            picker.Advance(Rectangle.Empty);
            if (picker.DialogResult != DialogResult.None) throw new Exception("O log foi pulado junto com as magias.");
            var log = new Rectangle(30, 260, 390, 120);
            picker.Advance(log);
            if (picker.DialogResult != DialogResult.OK || picker.LogArea != log || !picker.Area.IsEmpty)
                throw new Exception("A seleção exclusiva do log falhou.");
        }
        if (!Target.Accepts(new Size(85, 30)) || !Target.Accepts(new Size(800, 400)) ||
            Target.Accepts(new Size(84, 30)) || Target.Accepts(new Size(800, 401)))
            throw new Exception("A validação das dimensões falhou.");
        var mask = new byte[] { 0, 1, 0 };
        byte[] snapshot = null;
        CastMonitor.CopySnapshot(mask, ref snapshot);
        var first = snapshot;
        mask[1] = 0;
        if (snapshot[1] != 1) throw new Exception("A captura alterou uma cópia em uso pelo OCR.");
        CastMonitor.CopySnapshot(mask, ref snapshot);
        if (snapshot != first || snapshot[1] != 0) throw new Exception("O leitor deixou de reutilizar a cópia.");
        CastMonitor.CopySnapshot(new byte[] { 1, 0 }, ref snapshot);
        if (snapshot.Length != 2 || snapshot[0] != 1) throw new Exception("A cópia manteve o tamanho antigo.");
        mask[1] = 1;
        if (!CastMonitor.SameMask(mask, (byte[])mask.Clone()) ||
            CastMonitor.SameMask(mask, new byte[] { 0, 1, 1 }) || CastMonitor.SameMask(mask, null))
            throw new Exception("A conferência da máscara falhou.");

        using (var window = new MainWindow())
        {
            var buttons = window.Controls.OfType<Button>().ToArray();
            if (buttons.Length != 3 || buttons.Any(b => b.Enabled) ||
                !buttons.Select(b => b.Text).SequenceEqual(new[] { "Escolher pasta", "Iniciar", "Parar" }))
                throw new Exception("Os controles da janela não iniciaram no estado esperado.");
        }
        using (var dialog = new StartOptions(true))
            if (dialog.Manual || dialog.Remember || dialog.ActiveControl != dialog.CancelButton)
                throw new Exception("A tela de confirmação deve abrir no automático, sem histórico, com Cancelar em foco.");
    }
}
