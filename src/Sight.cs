using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

static class Sight
{
    // O compilador do .NET Framework usa metadados do WinRT separados por área.
    public static Task<T> WaitFor<T>(IAsyncOperation<T> op)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        op.Completed = (operation, status) =>
        {
            if (status == AsyncStatus.Canceled)
            {
                done.TrySetCanceled();
                return;
            }
            try { done.TrySetResult(operation.GetResults()); }
            catch (Exception error) { done.TrySetException(error); }
        };
        return done.Task;
    }

    static readonly object EngineLock = new object();
    static volatile OcrEngine engine;

    public static void Setup()
    {
        if (engine != null) return;
        lock (EngineLock)
        {
            if (engine != null) return;
            engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                  ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null)
                throw new InvalidOperationException("Instale o recurso de OCR do inglês (EUA) nas opções de idioma do Windows.");
        }
    }

    // O caminho de captura reutiliza os dois buffers. LockBits pode devolver uma
    // linha mais larga que o recorte, inclusive com as linhas em ordem inversa.
    public static byte[] Filter(Bitmap bmp, Rectangle rect, out int cnt,
                                byte[] pixels = null, byte[] mask = null)
    {
        int width = rect.Width, height = rect.Height;
        int size = checked(width * height);
        int bytes = checked(size * 4);
        if (pixels == null) pixels = new byte[bytes];
        if (mask == null) mask = new byte[size];
        if (pixels.Length < bytes || mask.Length < size)
            throw new ArgumentException("Buffer menor que a área selecionada.");

        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = width * 4;
            if (data.Stride == stride)
                Marshal.Copy(data.Scan0, pixels, 0, bytes);
            else
                for (int y = 0; y < height; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * stride, stride);
        }
        finally { bmp.UnlockBits(data); }

        int count = 0;
        for (int i = 0, p = 0; i < size; i++, p += 4)
        {
            int green = pixels[p + 1];
            if (green > 138 && pixels[p] < 48 && Math.Abs(pixels[p + 2] - green) < 15)
            {
                mask[i] = 1;
                count++;
            }
            else mask[i] = 0;
        }
        cnt = count;
        return mask;
    }

    // Cada dígito é a quantidade de pontos amarelos em uma coluna de texto.
    // A margem à direita evita confundir "exori gran" com "exori".
    sealed class Shape
    {
        public readonly int Height;
        public readonly string Phrase;
        public readonly string Columns;

        public Shape(int height, string phrase, string columns)
        {
            Height = height;
            Phrase = phrase;
            Columns = columns;
        }
    }

    static readonly Shape[] Shapes =
    {
        new Shape(6, "exori ico",  "463343004622640046226400661220660000066004622200462264"),
        new Shape(8, "utani hur",  "561166017822025336500661165007700000881165005611660066122"),
        new Shape(6, "exori hur",  "4633430046226400462264006612206600000661165005611660066122"),
        new Shape(8, "utevo lux",  "5611660178220463343003533530046226400000880056116600462264"),
        new Shape(6, "exura ico",  "4633430046226400561166006612202533650000066004622200462264"),
        new Shape(6, "exori gran", "46334300462264004622640066122066000004622660066122025336500661165"),
        new Shape(6, "exori min",  "46334300462264004622640066122066000006611651165006600661165"),
        new Shape(6, "exori",      "46334300462264004622640066122066")
    };

    // Somente contagens temporárias. Os quadros e as máscaras pertencem ao chamador.
    [ThreadStatic] static int[] rows;
    [ThreadStatic] static int[] columns;

    public static List<string> FindShapes(byte[] mask, int w, int h)
    {
        var hits = new List<string>();
        if (w < 50 || h < 6) return hits;
        if (rows == null || rows.Length < h) rows = new int[h];
        if (columns == null || columns.Length < w) columns = new int[w];

        int top = h, bottom = -1;
        int streak = 0;
        bool doubled = false;
        for (int y = 0, i = 0; y < h; y++)
        {
            int total = 0;
            for (int x = 0; x < w; x++) total += mask[i++];
            rows[y] = total;
            if (total != 0)
            {
                if (top == h) top = y;
                bottom = y;
            }
            streak = total >= 12 ? streak + 1 : 0;
            if (streak >= 12) doubled = true;
        }
        if (bottom < top) return hits;
        Scan(mask, w, top, bottom, 1, hits);
        if (doubled && w >= 100) Scan(mask, w, top, bottom, 2, hits);
        return hits;
    }

    static void Scan(byte[] mask, int w, int top, int bottom, int scale, List<string> hits)
    {
        int margin = 9 * scale;
        int threshold = 6 * scale;
        // Em 2× cada ponto da máscara original ocupa quatro posições.
        int budget = 4 * scale * scale;
        int last = w - 41 * scale;
        for (int height = 6 * scale; height <= 8 * scale; height += 2 * scale)
        {
            Array.Clear(columns, 0, w);
            for (int y = top; y <= bottom; y++)
            {
                // Janela deslizante. Ignora as linhas vazias acima e abaixo do texto.
                int previous = y - height;
                if (previous >= top && rows[previous] != 0)
                    for (int x = 0, i = previous * w; x < w; x++) columns[x] -= mask[i++];
                if (rows[y] == 0) continue;
                for (int x = 0, i = y * w; x < w; x++) columns[x] += mask[i++];
                if (y < height - 1 || rows[y] < threshold || rows[y - scale] < threshold ||
                    rows[y - 3 * scale] < threshold) continue;

                for (int left = margin; left <= last; left++)
                {
                    if (columns[left] < 3 * scale || columns[left - 1] > 0 || columns[left - 2] > 0)
                        continue;
                    int noise = 0;
                    for (int x = left - margin; x < left; x++) noise += columns[x];
                    if (noise > budget / 2) continue;
                    foreach (var shape in Shapes)
                    {
                        if (shape.Height * scale != height) continue;
                        int end = left + shape.Columns.Length * scale;
                        if (end + margin > w) continue;
                        int penalty = 0;
                        for (int x = left, j = 0; x < end && penalty <= budget; x += scale, j++)
                        {
                            int expected = (shape.Columns[j] - '0') * scale;
                            penalty += Math.Abs(expected - columns[x]);
                            if (scale == 2) penalty += Math.Abs(expected - columns[x + 1]);
                        }
                        if (penalty > budget) continue;
                        for (int x = end; x < end + margin; x++) penalty += columns[x];
                        if (penalty <= budget && !hits.Contains(shape.Phrase)) hits.Add(shape.Phrase);
                    }
                }
            }
        }
    }

    static readonly Regex CastLabel = new Regex(@"\bcasts\s*:\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A imagem nativa recebe uma cópia. Os buffers de ampliação deixam de ser
    // necessários antes de esperar o OCR, inclusive na leitura do Server Log.
    internal static SoftwareBitmap Prepare(byte[] mask, int w, int h, int pad)
    {
        // Afastar o texto das bordas ajuda o OCR. Recortar antes de ampliar
        // reduz o custo de converter a máscara para o formato do Windows.
        int left = w, right = -1, top = h, bottom = -1;
        for (int y = 0, i = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++, i++)
            {
                if (mask[i] == 0) continue;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                bottom = y;
            }
        }
        if (right - left < 16 || bottom - top < 4) return null;

        int limit = (int)OcrEngine.MaxImageDimension - 2 * pad;
        int zoom = Math.Min(3, limit / Math.Max(right - left + 1, bottom - top + 1));
        if (zoom < 1) throw new ArgumentException("Área grande demais para o OCR do Windows.");
        int width = (right - left + 1) * zoom + 2 * pad;
        int height = (bottom - top + 1) * zoom + 2 * pad;
        var scaled = new byte[width * height];
        for (int i = 0; i < scaled.Length; i++) scaled[i] = 255;
        for (int y = top; y <= bottom; y++)
        {
            int row = (pad + zoom * (y - top)) * width;
            for (int x = left; x <= right; x++)
            {
                if (mask[y * w + x] == 0) continue;
                int at = row + pad + zoom * (x - left);
                for (int dx = 0; dx < zoom; dx++) scaled[at + dx] = 0;
            }
            for (int dy = 1; dy < zoom; dy++) System.Buffer.BlockCopy(scaled, row, scaled, row + dy * width, width);
        }

        using (var writer = new DataWriter())
        {
            writer.WriteBytes(scaled);
            return SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),
                BitmapPixelFormat.Gray8, width, height, BitmapAlphaMode.Ignore);
        }
    }

    internal static bool AcceptLine(string text, string previous)
    {
        // Um prefixo isolado pode ser parte de uma frase encoberta. Uma
        // indicação de conjuração em outra parte da tela não confirma esta linha.
        string word = text.Trim().TrimEnd('.', '!', ':', ';', ',', ' ').ToLowerInvariant();
        if (word == "exori" || word == "ex0ri" || word == "exura" || word == "exevo" || word == "utura")
            return previous != null && CastLabel.IsMatch(previous);
        return word.Length > 0;
    }

    public static async Task<List<string>> OcrOnly(byte[] mask, int w, int h)
    {
        var lines = new List<string>();
        using (var image = Prepare(mask, w, h, 14))
        {
            if (image == null) return lines;
            Setup();
            var result = await WaitFor(engine.RecognizeAsync(image)).ConfigureAwait(false);
            string previous = null;
            foreach (var line in result.Lines)
            {
                string text = line.Text;
                if (AcceptLine(text, previous)) lines.Add(text);
                previous = text;
            }
        }
        return lines;
    }
}
