using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Coordenadas relativas à área interna da janela. Uma área vazia desliga só
// a leitura correspondente. O objeto não retém o quadro usado para calibrar.
sealed class AutoLayout
{
    public Rectangle Spells, Log, LogCheck, Notice, Battle, Equipment, MiniMap, Viewport;
    public double Scale { get; private set; }
    Point logTab;
    Scan tabGuard;

    AutoLayout() { Scale = 1; }

    public static AutoLayout Detect(Bitmap client)
    {
        var result = new AutoLayout();
        if (client == null || client.Width < 320 || client.Height < 240 ||
            client.Width > 8192 || client.Height > 4320) return result;
        HudReading hud;
        using (var strip = client.Clone(new Rectangle(0, 0, client.Width, 48), PixelFormat.Format32bppArgb))
            hud = Hud.Read(strip);
        if (!hud.Valid) return result;

        result.Scale = hud.Scale;
        var scan = new Scan(client, result.Scale);
        Rectangle view = scan.PlayArea(hud.Bars);
        if (view.IsEmpty) return result;
        result.Viewport = view;
        int cx = view.Left + view.Width / 2, cy = view.Top + view.Height / 2;
        int w = Math.Min(view.Width, Math.Min(800, scan.Px(440)));
        int h = Math.Min(view.Height / 2, scan.Px(155));
        result.Spells = new Rectangle(cx - w / 2, cy - h + scan.Px(40), w, h);
        w = Math.Min(view.Width, Math.Min(1200, scan.Px(660)));
        h = Math.Min(view.Height / 3, Math.Min(180, scan.Px(170)));
        result.Notice = new Rectangle(cx - w / 2, cy + scan.Px(8), w, h);
        result.Notice = Rectangle.Intersect(view, result.Notice);
        scan.FindLog(result, hud.Bars);
        scan.FindPanels(result, hud.Bars);
        return result;
    }

    // O cabeçalho e as linhas devem vir da mesma captura. Uma troca de aba
    // entre dois quadros não pode mandar uma conversa para o OCR do registro.
    public bool IsLogActive(Bitmap frame)
    {
        if (Log.IsEmpty || frame == null || frame.Size != LogCheck.Size) return false;
        if (tabGuard == null) tabGuard = new Scan(frame.Width, (int)(19 * Scale) + 1, Scale);
        try
        {
            tabGuard.Refresh(frame);
            return tabGuard.Matches(logTab.X, logTab.Y, Server) &&
                tabGuard.ActiveTab(logTab.X, logTab.Y, 0, frame.Width) &&
                tabGuard.BottomEdge();
        }
        finally { tabGuard.Clear(); }
    }

    // Para reconhecer os cabeçalhos, comparamos a largura, o tom do texto
    // e a quantidade de pontos claros em cada faixa de dez colunas.
    sealed class Label
    {
        public readonly int Width, Height, Tone, First;
        public readonly int[] Counts;
        public Label(int width, int height, int tone, int first, params int[] counts)
        {
            Width = width;
            Height = height;
            Tone = tone;
            First = first;
            Counts = counts;
        }
    }

    static readonly Label Server = new Label(70, 10, 223, 1, 38, 28, 24, 35, 13, 26, 42);
    static readonly Label Map = new Label(58, 10, 192, 0, 34, 40, 14, 42, 23, 32);
    static readonly Label List = new Label(63, 9, 144, 1, 42, 37, 38, 23, 34, 28, 12);

    sealed class Scan
    {
        readonly int width, height;
        readonly int[] pixels;
        readonly double scale;

        public Scan(int width, int height, double scale)
        {
            this.width = width;
            this.height = height;
            this.scale = scale;
            pixels = new int[width * height];
        }

        public Scan(Bitmap bitmap, double scale) : this(bitmap.Width, bitmap.Height, scale)
        {
            Refresh(bitmap);
        }

        public void Clear() { Array.Clear(pixels, 0, pixels.Length); }
        public bool BottomEdge() { return Light(0, height - 1, width, 90); }

        // Na checagem recorrente só copiamos o cabeçalho e a última linha.
        public void Refresh(Bitmap bitmap)
        {
            var bits = bitmap.LockBits(new Rectangle(0, 0, width, bitmap.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                if (bits.Stride == width * 4) Marshal.Copy(bits.Scan0, pixels, 0, (height - 1) * width);
                else for (int i = 0; i < height - 1; i++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0, i * bits.Stride), pixels, i * width, width);
                Marshal.Copy(IntPtr.Add(bits.Scan0, (bitmap.Height - 1) * bits.Stride), pixels,
                    (height - 1) * width, width);
            }
            finally { bitmap.UnlockBits(bits); }
        }

        public int Px(int value) { return (int)Math.Round(value * scale); }

        int Gray(int x, int y)
        {
            int p = pixels[y * width + x], g = (p >> 8) & 255;
            return Math.Abs((p & 255) - g) + Math.Abs(((p >> 16) & 255) - g) <= 6 ? g : -1;
        }

        bool Band(int x, int y, int length, int low, int high, int percent)
        {
            if (x < 0 || y < 0 || y >= height || x + length > width || length <= 0) return false;
            int hits = 0;
            for (int i = 0; i < length; i += 3)
            {
                int gray = Gray(x + i, y);
                if (gray >= low && gray <= high) hits++;
            }
            return hits * 100 >= percent * ((length + 2) / 3);
        }

        public bool Light(int x, int y, int length, int percent)
        {
            return Band(x, y, length, 100, 137, percent);
        }

        bool Dark(int x, int y)
        {
            int g = Gray(x, y);
            return g >= 10 && g <= 33;
        }

        // A moldura do mapa tem uma linha escura em cima, outra clara embaixo
        // e a proporção de 15 por 11 casas. Não extrapola até a região do chat.
        public Rectangle PlayArea(Rectangle bars)
        {
            int center = bars.Left + bars.Width / 2;
            for (int y = bars.Bottom + 1; y < Math.Min(height / 2, Px(210)); y++)
            {
                if (!Dark(center, y)) continue;
                int left = center, right = center;
                while (left > 0 && Dark(left - 1, y)) left--;
                while (right + 1 < width && Dark(right + 1, y)) right++;
                int span = right - left;
                if (span < 270 || span < bars.Width / 3 || Math.Abs(left + right - center * 2) > Px(30))
                    continue;
                int bottom = y + (int)Math.Round(span * 11d / 15);
                for (int b = bottom - Px(3); b <= bottom + Px(3) && b < height; b++)
                {
                    if (!Light(left + 1, b, span, 94)) continue;
                    // Uma área toda preta ou sem variação não confirma o mapa.
                    int low = 255, high = 0;
                    for (int row = y + 5; row < b - 4; row += 17)
                        for (int col = left + 5; col < right - 4; col += 17)
                        {
                            int v = (pixels[row * width + col] >> 8) & 255;
                            low = Math.Min(low, v);
                            high = Math.Max(high, v);
                        }
                    if (high - low >= 24) return Rectangle.FromLTRB(left + 1, y + 1, right + 1, b);
                }
            }
            return Rectangle.Empty;
        }

        bool Ink(int x, int y, Label label)
        {
            return Math.Abs(Gray(x, y) - label.Tone) <= 4;
        }

        public bool Matches(int x, int y, Label label)
        {
            if (x < 0 || y < 0 || x + Px(label.Width) > width || y + Px(label.Height) > height) return false;
            for (int k = 0; k < label.Counts.Length; k++)
            {
                int count = 0;
                for (int dx = 10 * k; dx < Math.Min(10 * k + 10, label.Width); dx++)
                    for (int dy = 0; dy < label.Height; dy++)
                        if (Ink(x + (int)((dx + .5) * scale), y + (int)((dy + .5) * scale), label)) count++;
                if (count != label.Counts[k]) return false;
            }
            return true;
        }

        Point Find(Rectangle region, Label label)
        {
            region = Rectangle.Intersect(new Rectangle(0, 0, width, height), region);
            int end = region.Right - Px(label.Width);
            for (int y = region.Top; y < region.Bottom; y++)
                for (int x = region.Left; x <= end; x++)
                {
                    if (!Ink(x, y, label) || (x > 0 && Ink(x - 1, y, label)) ||
                        (y > 0 && Ink(x, y - 1, label))) continue;
                    int top = y - Px(label.First);
                    if (Matches(x, top, label)) return new Point(x, top);
                }
            return Point.Empty;
        }

        public bool ActiveTab(int x, int y, int start, int span)
        {
            // A aba em primeiro plano interrompe a linha clara logo sob o texto.
            return Band(x, y + Px(11), Px(70), 46, 92, 90) &&
                Light(start, y + Px(15), span, 92) &&
                Band(start, y + Px(17), span, 0, 55, 90);
        }

        public void FindLog(AutoLayout layout, Rectangle bars)
        {
            int left = Math.Max(0, bars.Left - Px(6));
            int span = Math.Min(1200, Math.Min(bars.Right - left, Px(800)));
            if (span < 200) return;
            var search = Rectangle.FromLTRB(left, layout.Viewport.Bottom, left + span, height - Px(36));
            Point tab = Find(search, Server);
            if (tab.IsEmpty || !ActiveTab(tab.X, tab.Y, left, span)) return;
            int first = tab.Y + Px(19);
            for (int b = first + Math.Max(24, Px(22)); b < Math.Min(height, first + Px(380)); b++)
            {
                if (!Light(left, b, span, 90) || !Band(left, b + Px(2), span, 0, 55, 90)) continue;
                int from = Math.Max(first, b - Math.Min(180, Px(42)));
                layout.Log = Rectangle.FromLTRB(left, from, left + span, b);
                layout.LogCheck = Rectangle.FromLTRB(left, tab.Y, left + span, b + 1);
                layout.logTab = new Point(tab.X - left, 0);
                return;
            }
        }

        public void FindPanels(AutoLayout layout, Rectangle bars)
        {
            var right = Rectangle.FromLTRB(bars.Right, 0, width, height);
            var left = Rectangle.FromLTRB(0, 0, bars.Left, height);
            Point map = Find(right, Map);
            if (map.IsEmpty) map = Find(left, Map);
            if (!map.IsEmpty)
            {
                int x = map.X - Px(56), y = map.Y + Px(12), w = Px(170);
                if (Light(x, y - Px(2), w, 80) && Light(x, y + Px(181), w, 80))
                {
                    layout.MiniMap = new Rectangle(x, y, w, Px(180));
                    if (Light(x, y + Px(183), w, 75) && Light(x, y + Px(380), w, 60))
                        layout.Equipment = new Rectangle(x + Px(2), y + Px(214), Px(116), Px(164));
                }
            }
            Point battle = Find(right, List);
            if (battle.IsEmpty) battle = Find(left, List);
            if (battle.IsEmpty) return;
            int start = battle.X - Px(18), span = Px(156);
            int top = battle.Y + Px(14);
            if (!Light(start, top - Px(1), span, 75)) return;
            int end = Math.Min(height, top + Math.Min(180, Px(168)));
            for (int b = top + Px(3); b < end; b++)
                if (Light(start, b, span, 90)) { end = b; break; }
            if (end - top >= Px(20)) layout.Battle = Rectangle.FromLTRB(start, top, start + span, end);
        }
    }
}
