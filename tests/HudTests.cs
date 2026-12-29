using System;
using System.Drawing;

static class HudTests
{
    public static void Run()
    {
        using (var strip = new Bitmap(720, 48))
        {
            Reject(strip, "faixa vazia");
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(Color.Black);
                Pair(g, 7, false);
            }
            Reject(strip, "barras sem legendas");
            using (var g = Graphics.FromImage(strip)) Pair(g, 7, true);
            var reading = Hud.Read(strip);
            if (!reading.Valid || Math.Abs(reading.Health - .75) > .001 ||
                Math.Abs(reading.Mana - .25) > .001)
                throw new Exception("Falha ao medir barras preenchidas em sentidos opostos.");

            using (var g = Graphics.FromImage(strip))
                g.FillRectangle(Brushes.Black, 367, 7, 320, 12);
            Reject(strip, "barra de mana ausente");
            using (var g = Graphics.FromImage(strip))
            {
                Pair(g, 7, true);
                g.FillRectangle(Brushes.Black, 75, 7, 12, 12);
            }
            Reject(strip, "barra de vida encoberta");
            using (var g = Graphics.FromImage(strip))
            {
                Pair(g, 7, true);
                Pair(g, 27, true);
            }
            Reject(strip, "duas leituras possíveis");
        }
        foreach (double scale in new[] { 1.25, 1.5, 1.75, 2 })
        {
            using (var strip = new Bitmap((int)(720 * scale), 48))
            {
                using (var g = Graphics.FromImage(strip))
                {
                    g.Clear(Color.Black);
                    g.ScaleTransform((float)scale, (float)scale);
                    Pair(g, 5, true);
                }
                var read = Hud.Read(strip);
                if (!read.Valid || Math.Abs(read.Health - .75) > .01 || Math.Abs(read.Mana - .25) > .01)
                    throw new Exception("Falha na leitura das barras ampliadas em " + scale + "×.");
            }
        }
    }

    // Barras e legendas simuladas com retângulos, sem imagens do jogo.
    internal static void Pair(Graphics g, int top, bool labels)
    {
        using (var border = new SolidBrush(Color.FromArgb(115, 115, 115)))
        using (var blue = new SolidBrush(Color.FromArgb(0, 65, 152)))
        {
            g.FillRectangle(border, 41, top + 12, 321, 1);
            g.FillRectangle(border, 367, top + 12, 321, 1);
            g.FillRectangle(Brushes.Green, 41, top, 240, 12);
            g.FillRectangle(blue, 607, top, 80, 12);
            if (!labels) return;
            g.FillRectangle(Brushes.White, 196, top + 3, 10, 6);
            g.FillRectangle(Brushes.White, 522, top + 3, 10, 6);
        }
    }

    static void Reject(Bitmap strip, string reason)
    {
        var reading = Hud.Read(strip);
        if (reading.Valid || reading.Health != -1 || reading.Mana != -1)
            throw new Exception("A leitura deveria ter sido descartada por " + reason + ".");
    }
}
