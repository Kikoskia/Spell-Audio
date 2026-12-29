using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

struct HudReading
{
    public bool Valid;
    public double Health, Mana;
}

// Reconhece apenas o par horizontal na escala nativa. A moldura, as duas
// legendas e os preenchimentos em sentidos opostos precisam estar visíveis.
static class Hud
{
    static readonly HudReading Missing = new HudReading { Health = -1, Mana = -1 };
    [ThreadStatic] static int[] pixels;

    public static HudReading Read(Bitmap strip)
    {
        if (strip == null) return Missing;
        int w = strip.Width, h = strip.Height;
        if (w < 263 || w > 8192 || h < 16 || h > 100) return Missing;
        int size = w * h;
        if (pixels == null || pixels.Length < size) pixels = new int[size];
        var rect = new Rectangle(0, 0, w, h);
        try
        {
            var bits = strip.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (bits.Stride == w * 4) Marshal.Copy(bits.Scan0, pixels, 0, size);
                else for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), pixels, y * w, w);
            }
            finally { strip.UnlockBits(bits); }
            return Find(w, h);
        }
        finally { Array.Clear(pixels, 0, size); }
    }

    static HudReading Find(int width, int height)
    {
        HudReading result = Missing;
        // As duas bordas inferiores são claras, da mesma largura, com um
        // separador de cinco ou sete pontos. Rejeita cortes nas extremidades.
        for (int y = 13; y < height; y++)
        {
            int row = y * width;
            int previous = -1, length = 0;
            for (int x = 0; x < width; )
            {
                if (!Border(pixels[row + x])) { x++; continue; }
                int start = x;
                do { x++; } while (x < width && Border(pixels[row + x]));
                int run = x - start;
                if (run < 128) continue;
                int gap = start - previous - length;
                if (previous > 0 && x < width && (gap == 5 || gap == 7) && Math.Abs(run - length) <= 2)
                {
                    int top = row - width * 12;
                    double hp = Fraction(top + previous, length - 1, width, false);
                    double mp = Fraction(top + start, run - 1, width, true);
                    if (hp >= 0 && mp >= 0)
                    {
                        if (result.Valid) return Missing;
                        result = new HudReading { Valid = true, Health = hp, Mana = mp };
                    }
                }
                previous = start;
                length = run;
            }
        }
        return result;
    }

    static bool Border(int color)
    {
        int g = (color >> 8) & 255;
        return g >= 102 && g <= 132 && Math.Abs((color & 255) - g) <= 3 &&
            Math.Abs(((color >> 16) & 255) - g) <= 3;
    }

    // A primeira linha de preenchimento fica acima dos números. Na linha
    // central, confere a mesma divisão fora da área ocupada pela legenda.
    static double Fraction(int top, int width, int stride, bool mana)
    {
        int filled = 0, white = 0;
        bool ended = false;
        int center = width / 2;
        for (int i = 0; i < width; i++)
        {
            int x = mana ? width - 1 - i : i;
            int state = Classify(pixels[top + x], mana);
            if (state < 0) return -1;
            if (state == 1)
            {
                if (ended) return -1;
                filled++;
            }
            else if (!mana || i > 1) ended = true;

            if (Math.Abs(x - center) > 50)
            {
                if (Classify(pixels[top + x + stride * 7], mana) != state) return -1;
            }
            else
            {
                for (int y = 2; y <= 9; y++)
                {
                    int c = pixels[top + x + y * stride];
                    if ((c & 255) >= 200 && ((c >> 8) & 255) >= 200 && ((c >> 16) & 255) >= 200)
                        white++;
                }
            }
        }
        // Sem cor ou sem as duas legendas, a leitura não confirma o jogo.
        if (filled == 0 || white < 15 || white > 420) return -1;
        return filled >= width - 1 ? 1 : (double)filled / width;
    }

    static int Classify(int color, bool mana)
    {
        int r = (color >> 16) & 255, g = (color >> 8) & 255, b = color & 255;
        if (g <= 60 && Math.Abs(g - r) <= 3 && Math.Abs(g - b) <= 3) return 0;
        if (mana) return r <= 24 && b >= 95 && g >= 38 && b > g + 45 ? 1 : -1;
        return b <= 25 && Math.Max(r, g) >= 85 ? 1 : -1;
    }
}
