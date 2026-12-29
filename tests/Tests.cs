using System;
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
                VisionTests.Run();
                HudTests.Run();
                EventTests.Run();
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
            }
            else if ((args[0] == "audio" || args[0] == "musica") && args.Length <= 2)
            {
                var book = new Catalog(args.Length == 2 ? args[1] : Catalog.DefaultFolder());
                Console.WriteLine("{0} efeitos, {1} arquivos de som e {2} músicas.", book.Effects.Count, book.LocalClips.Count, book.Music.Length);
                if (args[0] == "musica") Task.Run(() => MusicTests.Run(book.Music)).GetAwaiter().GetResult();
                else Task.Run(() => AudioTests.Run(book)).GetAwaiter().GetResult();
            }
            else if (args[0] == "tempo" && (args.Length == 2 || args.Length == 3))
                Replay.Run(new Catalog(args.Length == 3 ? args[2] : Catalog.DefaultFolder()), args[1]);
            else
                throw new ArgumentException("Use Testes.exe, Testes.exe catalogo [Tibia], Testes.exe audio [Tibia], Testes.exe musica [Tibia] ou Testes.exe tempo <pasta dos PNGs> [Tibia].");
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
        if (!Target.Accepts(new Size(85, 30)) || !Target.Accepts(new Size(800, 400)) ||
            Target.Accepts(new Size(84, 30)) || Target.Accepts(new Size(800, 401)))
            throw new Exception("A validação das dimensões falhou.");
        var mask = new byte[] { 0, 1, 0 };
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
    }
}
