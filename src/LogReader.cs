using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Media.Ocr;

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

    // A máscara é consumida antes da primeira espera assíncrona. Cada região
    // deve usar um leitor próprio, com apenas uma operação em andamento.
    public Task<List<string>> ReadText(Bitmap crop)
    {
        return Read(Mask(crop), crop.Width, crop.Height);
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
        using (var image = Sight.Prepare(mask, width, height, 16))
        {
            if (image == null) return lines;
            if (engine == null)
            {
                engine = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
                      ?? OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null)
                    throw new InvalidOperationException("Instale o recurso de OCR do inglês (EUA) no Windows.");
            }
            var result = await Sight.WaitFor(engine.RecognizeAsync(image)).ConfigureAwait(false);
            // O horário faz parte da linha e ajuda a distinguir mensagens repetidas.
            foreach (var line in result.Lines)
            {
                string text = line.Text.Trim();
                if (text.Length > 0) lines.Add(text);
            }
        }
        return lines;
    }
}
