using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

// O monitor agenda no máximo uma leitura por vez. Esta instância de OCR é
// independente da usada para as palavras de magia.
sealed class LogReader
{
    OcrEngine engine;
    int[] pixels;
    byte[] mask;

    public void Clear()
    {
        pixels = null;
        mask = null;
    }

    // A máscara vale até a próxima captura. O chamador copia apenas as
    // mudanças que precisam de OCR, antes de enviá-las à tarefa em segundo plano.
    public byte[] Mask(Bitmap frame)
    {
        int w = frame.Width, h = frame.Height;
        CheckSize(w, h);
        int size = w * h;
        if (mask == null || mask.Length != size)
        {
            pixels = new int[size];
            mask = new byte[size];
        }
        var rect = new Rectangle(0, 0, w, h);
        var data = frame.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            if (data.Stride == w * 4) Marshal.Copy(data.Scan0, pixels, 0, size);
            else for (int y = 0; y < h; y++)
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * w, w);
        }
        finally { frame.UnlockBits(data); }

        // Letras brancas, cinza-claras e coloridas sobre o fundo escuro do log.
        // O limite por canal preserva inclusive texto vermelho ou azul puro.
        for (int i = 0; i < size; i++)
        {
            int p = pixels[i];
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            mask[i] = (byte)(r >= 145 || g >= 145 || b >= 145 ? 1 : 0);
        }
        Array.Clear(pixels, 0, size);
        return mask;
    }

    static void CheckSize(int width, int height)
    {
        if (width < 1 || height < 1 || width > 1200 || height > 180)
            throw new ArgumentException("Área do registro fora dos limites de leitura.");
    }

    public async Task<List<string>> Read(byte[] mask, int width, int height)
    {
        CheckSize(width, height);
        if (mask == null || mask.Length != width * height)
            throw new ArgumentException("A máscara do registro não corresponde ao recorte.");
        var lines = new List<string>();
        int left = width, right = -1, top = height, bottom = -1;
        for (int y = 0, i = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++, i++)
            {
                if (mask[i] == 0) continue;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                bottom = y;
            }
        }
        if (right - left < 16 || bottom - top < 4) return lines;
        if (engine == null)
        {
            engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                  ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null)
                throw new InvalidOperationException("Instale o recurso de OCR do inglês (EUA) no Windows.");
        }

        const int margin = 16;
        int limit = (int)OcrEngine.MaxImageDimension - 2 * margin;
        int scale = Math.Min(3, limit / Math.Max(right - left + 1, bottom - top + 1));
        if (scale < 1) throw new ArgumentException("O recorte excede a capacidade do OCR do Windows.");
        int w = (right - left + 1) * scale + 2 * margin;
        int h = (bottom - top + 1) * scale + 2 * margin;
        byte[] gray = new byte[w * h];
        for (int i = 0; i < gray.Length; i++) gray[i] = 255;
        for (int y = top; y <= bottom; y++)
        {
            int row = (margin + (y - top) * scale) * w;
            for (int x = left; x <= right; x++)
            {
                if (mask[y * width + x] == 0) continue;
                int at = row + margin + (x - left) * scale;
                for (int dx = 0; dx < scale; dx++) gray[at + dx] = 0;
            }
            for (int dy = 1; dy < scale; dy++) System.Buffer.BlockCopy(gray, row, gray, row + dy * w, w);
        }

        using (var writer = new DataWriter())
        {
            writer.WriteBytes(gray);
            using (var image = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),
                       BitmapPixelFormat.Gray8, w, h, BitmapAlphaMode.Ignore))
            {
                var result = await Sight.WaitFor(engine.RecognizeAsync(image)).ConfigureAwait(false);
                // O horário faz parte da linha e ajuda a distinguir mensagens repetidas.
                foreach (var line in result.Lines)
                {
                    string text = line.Text.Trim();
                    if (text.Length > 0) lines.Add(text);
                }
            }
        }
        return lines;
    }
}
