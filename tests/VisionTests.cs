using System;
using System.Drawing;
using System.Drawing.Imaging;

static class VisionTests
{
    public static void Run()
    {
        CheckFilter();
        CheckScale(1);
        CheckScale(2);
        CheckLog();
        if (Sight.AcceptLine("Ex0ri!", null) || Sight.AcceptLine("exura", "Fulano casts: utani hur") ||
            !Sight.AcceptLine("Exori", "Fulano casts:") || !Sight.AcceptLine("exori gran", null))
            throw new Exception("A validação de prefixos isolados do OCR falhou.");
        if (Sight.FindShapes(new byte[1], 1, 1).Count != 0)
            throw new Exception("A máscara mínima gerou uma correspondência.");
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
