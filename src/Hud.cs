using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

struct HudReading
{
    public bool Valid;
    public double Health, Mana;
    public Rectangle Bars;
    public double Scale;
}

// Reconhece apenas o par horizontal. A moldura, as duas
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
        // separador de cinco ou sete pontos na escala nativa.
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
                if (previous > 0 && x < width && gap >= 4 && gap <= 15 && Math.Abs(run - length) <= 5)
                {
                    // A primeira linha de cor fica entre 12 e 24 pixels acima
                    // da borda, conforme a escala da interface (100% a 200%).
                    for (int depth = 12; depth <= 24 && depth <= y; depth += 3)
                    {
                        double scale = depth / 12d;
                        if (Math.Min(Math.Abs(gap - 5 * scale), Math.Abs(gap - 7 * scale)) > .9) continue;
                        int top = row - width * depth;
                        int edge = (int)Math.Round(scale);
                        double hp = Fraction(top + previous, length - edge, width, false, scale);
                        if (hp < 0) continue;
                        double mp = Fraction(top + start, run - edge, width, true, scale);
                        if (mp < 0) continue;
                        // Uma borda ampliada pode ocupar duas linhas.
                        if (result.Valid)
                        {
                            if (result.Bars.Left == previous && result.Bars.Right == x &&
                                y - result.Bars.Bottom <= 1) break;
                            return Missing;
                        }
                        result = new HudReading { Valid = true, Health = hp, Mana = mp,
                            Bars = Rectangle.FromLTRB(previous, y - depth, x, y), Scale = scale };
                        break;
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
    static double Fraction(int top, int width, int stride, bool mana, double scale)
    {
        int filled = 0, white = 0;
        bool ended = false;
        int center = width / 2;
        int row = (int)Math.Round(7 * scale) * stride;
        int half = (int)(50 * scale);
        int first = (int)(2 * scale), end = (int)(10 * scale);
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
            else if (!mana || i >= first) ended = true;

            if (Math.Abs(x - center) > half)
            {
                if (Classify(pixels[top + x + row], mana) != state) return -1;
            }
            else
            {
                for (int y = first; y < end; y++)
                {
                    int c = pixels[top + x + y * stride];
                    if ((c & 255) >= 200 && ((c >> 8) & 255) >= 200 && ((c >> 16) & 255) >= 200)
                        white++;
                }
            }
        }
        // Sem cor ou sem as duas legendas, a leitura não confirma o jogo.
        if (filled == 0 || white < 15 * scale * scale || white > 420 * scale * scale) return -1;
        return filled >= width - scale ? 1 : (double)filled / width;
    }

    static int Classify(int color, bool mana)
    {
        int r = (color >> 16) & 255, g = (color >> 8) & 255, b = color & 255;
        if (g <= 60 && Math.Abs(g - r) <= 3 && Math.Abs(g - b) <= 3) return 0;
        if (mana) return r <= 24 && b >= 95 && g >= 38 && b > g + 45 ? 1 : -1;
        return b <= 25 && Math.Max(r, g) >= 85 ? 1 : -1;
    }
}
