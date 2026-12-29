using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;

static class SceneTests
{
    static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    static async Task<System.Collections.Generic.List<string>> Read(string text, int width, int height)
    {
        using (var frame = new Bitmap(width, height))
        using (var face = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            using (var g = Graphics.FromImage(frame))
            {
                g.Clear(Color.FromArgb(30, 30, 30));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text, face, Brushes.White, 8, 8);
            }
            return await new LogReader().ReadText(frame);
        }
    }

    public static async Task Ocr()
    {
        var events = new Events();
        events.Observe(new string[0], 0);
        events.Notices(new string[0], 0);
        var banner = await Read("Achievement unlocked", 660, 170);
        Check(events.Notices(banner, 1).Contains(2772), "O OCR não reconheceu o aviso sintético.");
        var log = await Read("10:31:01 Your attack missed.", 800, 41);
        Check(events.Observe(log, 1).Contains(12), "O OCR não reconheceu a falha de ataque.");
        events.Battle(await Read("Dragon", 156, 168));
        events.Health(1, 1);
        Check(events.Health(.96, 2) == 102, "O OCR não reconheceu a criatura.");
        Console.WriteLine("OCR do Windows aprovado para aviso, registro e lista de batalha sintéticos.");
    }

    public static void Run(Catalog book, string root)
    {
        var stable = new StableHint();
        Check(stable.Update(3) == 0 && stable.Update(3) == 3 && stable.Update(0) == 0 &&
            stable.Update(3) == 0, "O contexto não exigiu duas confirmações.");
        stable.Reset();
        Check(stable.Update(3) == 0, "Contexto herdado após a pausa.");

        var impacts = new Impacts();
        Check(impacts.Allow(2002, true, 0) && !impacts.Allow(2002, false, .2) &&
            impacts.Allow(2002, false, .33) && !impacts.Allow(2002, true, .45) &&
            impacts.Allow(2005, true, .45) && impacts.Allow(2772, false, .45),
            "A conciliação do log com as animações falhou.");
        using (var view = new Bitmap(320, 224))
        {
            var animation = new Animation();
            using (var g = Graphics.FromImage(view)) g.Clear(Color.Black);
            Check(animation.Scan(view, 0).Count == 0, "Uma cena estática gerou efeitos.");
            using (var g = Graphics.FromImage(view))
            {
                g.FillRectangle(Brushes.OrangeRed, 32, 64, 16, 32);
                g.FillRectangle(Brushes.Gold, 48, 64, 16, 32);
                g.FillRectangle(Brushes.Cyan, 224, 64, 16, 32);
                g.FillRectangle(Brushes.White, 240, 64, 16, 32);
            }
            var hits = animation.Scan(view, .07);
            Check(hits.Count == 2 && hits[0].Id == 2002 && hits[0].Pan < 0 &&
                hits[1].Id == 2005 && hits[1].Pan > 0, "Efeitos simultâneos ou estéreo incorretos.");
            Check(animation.Scan(view, .14).Count == 0, "Efeito repetido no mesmo quadro.");
            using (var g = Graphics.FromImage(view)) g.Clear(Color.Blue);
            Check(animation.Scan(view, .21).Count == 0 && !References.Water(view),
                "Mudança global confundida com ataque ou ambiente perdido.");
            animation.Clear();
            using (var g = Graphics.FromImage(view)) g.FillRectangle(Brushes.ForestGreen, 50, 20, 44, 180);
            Check(References.Water(view), "Ambiente costeiro não reconhecido.");
            Check(animation.Scan(view, .28).Count == 0, "Pausa não limpou a referência de animação.");
        }
        string folder = Path.Combine(root, "referencias");
        Directory.CreateDirectory(folder);
        using (var sample = new Bitmap(16, 16))
        using (var panel = new Bitmap(110, 180))
        {
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    sample.SetPixel(x, y, Color.FromArgb(x * 12, y * 10, 33));
            sample.Save(Path.Combine(folder, "arma-3.png"), ImageFormat.Png);
            sample.Save(Path.Combine(folder, "musica-8-1.png"), ImageFormat.Png);
            var refs = new References();
            refs.Load(book, folder);
            Check(refs.Match(panel, true) == 0 && !References.Water(panel), "Falso positivo em painel vazio.");
            using (var g = Graphics.FromImage(panel)) g.DrawImageUnscaled(sample, 94, 164);
            Check(refs.Match(panel, true) == 3 && refs.Match(panel, false) == 1,
                "Referência na borda não reconhecida.");
            panel.SetPixel(94, 164, Color.FromArgb(0, sample.GetPixel(0, 0)));
            Check(refs.Match(panel, true) == 3, "Alfa da captura alterou o resultado.");
            panel.SetPixel(95, 165, Color.Red);
            Check(refs.Match(panel, true) == 0, "O comparador aceitou uma imagem diferente.");
            File.WriteAllBytes(Path.Combine(folder, "arma-3-2.png"), new byte[40]);
            try { new References().Load(book, folder); }
            catch (InvalidDataException) { return; }
            throw new Exception("PNG inválido aceito.");
        }
    }
}
