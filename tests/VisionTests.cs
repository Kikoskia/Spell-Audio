using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;

static class VisionTests
{
    public static void Run()
    {
        CheckFilter();
        CheckScale(1);
        CheckScale(2);
        CheckLog();
        CheckLayout(1);
        CheckLayout(2);
        if (Sight.AcceptLine("Ex0ri!", null) || Sight.AcceptLine("exura", "Fulano casts: utani hur") ||
            !Sight.AcceptLine("Exori", "Fulano casts:") || !Sight.AcceptLine("exori gran", null))
            throw new Exception("A validação de prefixos isolados do OCR falhou.");
        if (Sight.FindShapes(new byte[1], 1, 1).Count != 0)
            throw new Exception("A máscara mínima gerou uma correspondência.");
    }

    static void CheckLayout(int scale)
    {
        // Moldura, legenda abstrata e barras sintéticas. Não há captura do cliente.
        using (var image = new Bitmap(1024 * scale, 768 * scale))
        {
            if (!AutoLayout.Detect(image).Viewport.IsEmpty)
                throw new Exception("Uma janela vazia liberou a leitura.");
            using (var g = Graphics.FromImage(image))
            {
                g.ScaleTransform(scale, scale);
                g.Clear(Color.Black);
                HudTests.Pair(g, 5, true);
            }
            if (!AutoLayout.Detect(image).Viewport.IsEmpty)
                throw new Exception("Uma janela sem mapa liberou a leitura.");
            using (var g = Graphics.FromImage(image))
            using (var dark = new SolidBrush(Color.FromArgb(21, 21, 21)))
            using (var tab = new SolidBrush(Color.FromArgb(70, 70, 70)))
            using (var light = new SolidBrush(Color.FromArgb(115, 115, 115)))
            using (var ink = new SolidBrush(Color.FromArgb(223, 223, 223)))
            {
                g.ScaleTransform(scale, scale);
                g.FillRectangle(dark, 64, 62, 601, 1);
                g.FillRectangle(Brushes.DarkGreen, 120, 155, 135, 130);
                g.FillRectangle(light, 65, 503, 601, 1);
                g.FillRectangle(tab, 35, 679, 652, 1);
                g.FillRectangle(light, 35, 683, 652, 1);
                g.FillRectangle(light, 35, 730, 652, 1);
                int[] counts = { 38, 28, 24, 35, 13, 26, 42 };
                for (int k = 0; k < counts.Length; k++)
                    for (int i = 0; i < counts[k]; i++)
                        g.FillRectangle(ink, 220 + k * 10 + i % 10, 669 + i / 10, 1, 1);
            }
            var layout = AutoLayout.Detect(image);
            if (layout.Viewport.IsEmpty || !layout.Viewport.Contains(layout.Spells) ||
                !layout.Viewport.Contains(layout.Notice) || layout.Log.IsEmpty ||
                !layout.LogCheck.Contains(layout.Log) || layout.Log.IntersectsWith(layout.Viewport) ||
                !layout.Battle.IsEmpty || !layout.MiniMap.IsEmpty || !layout.Equipment.IsEmpty)
                throw new Exception("Geometria de leitura inválida em " + scale + "×.");
            using (var log = image.Clone(layout.LogCheck, PixelFormat.Format32bppArgb))
            {
                if (!layout.IsLogActive(log)) throw new Exception("A aba ativa não foi reconhecida.");
                using (var g = Graphics.FromImage(log))
                    g.FillRectangle(Brushes.DimGray, 0, 0, log.Width, 11 * scale);
                if (layout.IsLogActive(log)) throw new Exception("A troca de aba não interrompeu a leitura.");
            }
        }
    }

    // Teste local opcional. Exibe contagens, sem nomes de arquivo, texto ou imagens.
    public static void Samples(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("Selecione uma pasta local.");
        var root = new DirectoryInfo(folder);
        if (root.FullName.StartsWith(@"\\") || root.Parent == null)
            throw new ArgumentException("Use uma pasta de amostras em uma unidade local.");
        var drive = new DriveInfo(root.Root.FullName);
        if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
            throw new ArgumentException("As amostras devem estar em uma unidade local.");
        var path = new Stack<DirectoryInfo>();
        for (var dir = root; dir != null; dir = dir.Parent) path.Push(dir);
        foreach (var dir in path)
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new DirectoryNotFoundException("Selecione uma pasta local existente e sem links.");

        int total = 0, scenes = 0, spells = 0, logs = 0, battles = 0, maps = 0, items = 0;
        // Percorra só a pasta informada e seus descendentes, nunca os ancestrais validados.
        path.Clear();
        path.Push(root);
        while (path.Count > 0)
        {
            var dir = path.Pop();
            foreach (var child in dir.EnumerateDirectories())
                if ((child.Attributes & FileAttributes.ReparsePoint) == 0) path.Push(child);
            foreach (var file in dir.EnumerateFiles("*.png"))
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                using (var image = new Bitmap(file.FullName))
                {
                    total++;
                    var layout = AutoLayout.Detect(image);
                    if (layout.Viewport.IsEmpty) continue;
                    scenes++;
                    int count;
                    byte[] mask = Sight.Filter(image, layout.Spells, out count);
                    if (count >= 45 && Sight.FindShapes(mask, layout.Spells.Width, layout.Spells.Height).Count > 0)
                        spells++;
                    if (!layout.Log.IsEmpty)
                    {
                        using (var guard = image.Clone(layout.LogCheck, PixelFormat.Format32bppArgb))
                            if (layout.IsLogActive(guard)) logs++;
                    }
                    if (!layout.Battle.IsEmpty) battles++;
                    if (!layout.MiniMap.IsEmpty) maps++;
                    if (!layout.Equipment.IsEmpty) items++;
                }
            }
        }
        if (total == 0) throw new InvalidOperationException("A pasta não contém imagens PNG.");
        Console.WriteLine("Imagens {0}, mapa de jogo {1}, magias por forma {2}, registro ativo {3}, " +
            "batalha {4}, minimapa {5}, equipamento {6}.", total, scenes, spells, logs, battles, maps, items);
    }

    static void CheckLog()
    {
        var reader = new LogReader();
        using (var image = new Bitmap(200, 24))
        {
            image.SetPixel(1, 0, Color.Red);
            image.SetPixel(2, 0, Color.Lime);
            image.SetPixel(3, 0, Color.Blue);
            image.SetPixel(4, 0, Color.White);
            image.SetPixel(5, 0, Color.FromArgb(70, 70, 70));
            var mask = reader.Mask(image);
            if (Array.FindAll(mask, b => b != 0).Length != 4 ||
                reader.Read(mask, 200, 24).GetAwaiter().GetResult().Count != 0)
                throw new Exception("O leitor do registro confundiu cores ou tentou ler ruído.");
            reader.Clear();
            if (ReferenceEquals(mask, reader.Mask(image)))
                throw new Exception("A sessão anterior deixou uma máscara ativa.");
        }
    }

    static void CheckFilter()
    {
        using (var image = new Bitmap(8, 4, PixelFormat.Format32bppArgb))
        {
            // Há um pixel amarelo fora da área. Ele não deve entrar na contagem.
            var area = new Rectangle(1, 1, 5, 2);
            image.SetPixel(0, 0, Color.Yellow);
            image.SetPixel(1, 1, Color.FromArgb(153, 139, 47));
            image.SetPixel(2, 1, Color.FromArgb(138, 138, 0));
            image.SetPixel(3, 1, Color.FromArgb(154, 139, 0));
            image.SetPixel(4, 1, Color.FromArgb(255, 255, 48));
            image.SetPixel(5, 2, Color.Yellow);
            var pixels = new byte[40];
            var mask = new byte[10];
            int count;
            var result = Sight.Filter(image, area, out count, pixels, mask);
            if (!ReferenceEquals(mask, result) || count != 2 || mask[0] != 1 || mask[9] != 1)
                throw new Exception("O filtro de cor não respeitou o recorte ou os limites do amarelo.");

            image.SetPixel(1, 1, Color.White);
            image.SetPixel(5, 2, Color.Black);
            Sight.Filter(image, area, out count, pixels, mask);
            if (count != 0 || Array.Exists(mask, value => value != 0))
                throw new Exception("Sobraram pontos do quadro anterior no buffer reutilizado.");
        }
    }

    static void CheckScale(int scale)
    {
        // Histograma artificial com as barras alinhadas no topo, sem usar capturas.
        const string bars = "46334300462264004622640066122066";
        int width = (bars.Length + 18) * scale;
        int height = 6 * scale;
        var mask = new byte[width * height];
        for (int x = 0; x < bars.Length * scale; x++)
            for (int y = 0; y < (bars[x / scale] - '0') * scale; y++)
                mask[y * width + 9 * scale + x] = 1;

        var hits = Sight.FindShapes(mask, width, height);
        if (hits.Count != 1 || hits[0] != "exori")
            throw new Exception("Falha na margem mínima de leitura em escala " + scale + "×.");

        // Uma segunda palavra começa logo após a primeira.
        for (int y = 0; y < height; y++)
            for (int x = 0; x < scale; x++)
                mask[y * width + width - 4 * scale + x] = 1;
        if (Sight.FindShapes(mask, width, height).Count != 0)
            throw new Exception("O início de uma frase foi aceito como uma magia completa.");
    }
}
