using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// A janela de seleção é translúcida. Nenhuma captura é feita nesta etapa.
sealed class AreaPicker : Form
{
    Point start;
    Rectangle box;
    bool dragging;
    readonly Font tip = new Font("Segoe UI", 12, FontStyle.Bold);
    public Rectangle Area { get; private set; }
    public Rectangle LogArea { get; private set; }
    bool second;
    readonly bool allowLog;
    readonly Rectangle game;

    public AreaPicker(Rectangle game, bool allowLog)
    {
        this.allowLog = allowLog;
        this.game = game;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = game;
        TopMost = true;
        ShowInTaskbar = false;
        Opacity = .49;
        BackColor = Color.FromArgb(9, 24, 39);
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;
        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            if (e.KeyCode == Keys.Enter && !dragging)
            {
                e.SuppressKeyPress = true;
                if (!enterHeld) Advance(Rectangle.Empty);
                enterHeld = true;
            }
        };
        KeyUp += (s, e) => { if (e.KeyCode == Keys.Enter) enterHeld = false; };
        Deactivate += (s, e) => { if (Visible && DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel; };
    }

    bool enterHeld;

    internal void Advance(Rectangle selection)
    {
        if (second) LogArea = selection;
        else Area = selection;
        if (second || !allowLog) DialogResult = DialogResult.OK;
        else
        {
            second = true;
            box = Rectangle.Empty;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) { DialogResult = DialogResult.Cancel; return; }
        start = e.Location;
        dragging = Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        box = Rectangle.FromLTRB(Math.Min(e.X, start.X), Math.Min(e.Y, start.Y),
            Math.Max(e.X, start.X), Math.Max(e.Y, start.Y));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) return;
        OnMouseMove(e);
        dragging = Capture = false;
        if (ValidBox()) Advance(RectangleToScreen(box));
        box = Rectangle.Empty;
        Invalidate();
    }

    bool ValidBox()
    {
        return (second ? Target.AcceptsLog(box.Size) : Target.Accepts(box.Size)) &&
            game.Contains(RectangleToScreen(box));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        string text = (second
            ? "2 de 2   •   Marque as últimas linhas do Server Log, incluindo o horário (200–1200 × 24–180 px)."
            : (allowLog ? "1 de 2   •   " : "") + "Marque as palavras amarelas da magia (85–800 × 30–400 px).")
            + "\nEnter para pular esta área.   Esc cancela.";
        var label = new Rectangle(10, 32, ClientSize.Width - 20, ClientSize.Height - 32);
        TextRenderer.DrawText(e.Graphics, text, tip, label, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        if (!Area.IsEmpty)
        {
            using (var pen = new Pen(Color.Aquamarine, 2))
                e.Graphics.DrawRectangle(pen, RectangleToClient(Area));
        }
        if (!dragging) return;
        var color = ValidBox() ? Color.Aquamarine : Color.Orange;
        using (var pen = new Pen(color, 3)) e.Graphics.DrawRectangle(pen, box);
        TextRenderer.DrawText(e.Graphics, box.Width + " × " + box.Height, tip,
            new Point(box.Left, Math.Max(0, box.Top - tip.Height - 4)), color);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
    }
}

// Consulta apenas a janela, sem abrir o processo que a criou.
sealed class Target
{
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder buffer, int size);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Bounds bounds);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);

    readonly IntPtr window;
    readonly uint pid;
    Bounds initial;
    Point[] checks;
    readonly Point[] extra = new Point[9];
    readonly Point[] topChecks = new Point[9];
    readonly StringBuilder title = new StringBuilder(256);
    readonly string initialTitle;
    public Rectangle Area { get; private set; }
    public Rectangle LogArea { get; private set; }
    public Rectangle TopStrip { get; private set; }
    public Rectangle Client { get; private set; }
    public bool Automatic { get; private set; }
    public string Character { get { return initialTitle.Substring("RubinOT Client - ".Length).Trim(); } }

    public static bool Accepts(Size size)
    {
        return size.Width >= 85 && size.Width <= 800 && size.Height >= 30 && size.Height <= 400;
    }

    public static Target Foreground()
    {
        return new Target(GetForegroundWindow(), Rectangle.Empty, Rectangle.Empty) { Automatic = true };
    }

    public static bool AcceptsLog(Size size)
    {
        return size.Width >= 200 && size.Width <= 1200 && size.Height >= 24 && size.Height <= 180;
    }

    internal static bool InGame(string value)
    {
        const string prefix = "RubinOT Client - ";
        if (value == null || !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        string suffix = value.Substring(prefix.Length).Trim().ToLowerInvariant();
        return suffix.Length >= 2 && suffix.Length < 64 && char.IsLetter(suffix[0]) &&
            !suffix.Contains("login") && !suffix.Contains("character list") &&
            !suffix.Contains("connecting") && !suffix.Contains("seleção de personagem");
    }

    public Target WithAreas(Rectangle area, Rectangle log)
    {
        var target = new Target(window, area, log);
        if (pid != target.pid || Client != target.Client || initialTitle != target.initialTitle)
            throw new ArgumentException("A janela mudou durante a seleção. Inicie novamente.");
        return target;
    }

    Target(IntPtr selected, Rectangle area, Rectangle log)
    {
        if ((!area.IsEmpty && !Accepts(area.Size)) || (!log.IsEmpty && !AcceptsLog(log.Size)))
            throw new ArgumentException("Marque novamente as áreas de leitura.");
        window = selected;
        GetWindowText(window, title, title.Capacity);
        initialTitle = title.ToString();
        Bounds client;
        Point origin = Point.Empty;
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out pid) == 0 ||
            pid == OwnId() || !InGame(initialTitle) || !GetWindowRect(window, out initial) ||
            !GetClientRect(window, out client) || !ClientToScreen(window, ref origin))
            throw new ArgumentException("Entre com o personagem e deixe o cliente do RubinOT em primeiro plano.");
        Client = new Rectangle(origin, new Size(client.Right, client.Bottom));
        TopStrip = new Rectangle(origin.X, origin.Y, client.Right, 48);
        var monitor = Screen.FromRectangle(Client).Bounds;
        if (!Fits(Client) ||
            !monitor.Contains(Client) || (!area.IsEmpty && !Client.Contains(area)) ||
            (!log.IsEmpty && !Client.Contains(log)))
            throw new ArgumentException("Deixe o jogo em um monitor e marque as áreas dentro da janela.");
        SetAreas(area, log);
        Points(TopStrip, topChecks, 0);
    }

    static bool Fits(Rectangle box)
    {
        return box.Width >= 320 && box.Width <= 8192 && box.Height >= 120 &&
            box.Height <= 8192 && (long)box.Width * box.Height <= 33554432;
    }

    public void SetAreas(Rectangle area, Rectangle log)
    {
        if ((!area.IsEmpty && (!Accepts(area.Size) || !Client.Contains(area))) ||
            (!log.IsEmpty && (!AcceptsLog(log.Size) || !Client.Contains(log))))
            throw new ArgumentException("As áreas de leitura estão fora da janela.");
        Area = area;
        LogArea = log;
        checks = new Point[(area.IsEmpty ? 0 : 9) + (log.IsEmpty ? 0 : 9)];
        if (!area.IsEmpty) Points(area, checks, 0);
        if (!log.IsEmpty) Points(log, checks, area.IsEmpty ? 0 : 9);
    }

    public bool Uncovered(Rectangle box)
    {
        if (box.Width < 3 || box.Height < 3 || !Client.Contains(box)) return false;
        Points(box, extra, 0);
        return !Covered(extra);
    }

    static void Points(Rectangle area, Point[] points, int i)
    {
        foreach (int x in new[] { 1, area.Width / 2, area.Width - 2 })
            foreach (int y in new[] { 1, area.Height / 2, area.Height - 2 })
                points[i++] = new Point(area.X + x, area.Y + y);
    }

    static int OwnId()
    {
        using (var self = Process.GetCurrentProcess()) return self.Id;
    }

    public enum State { Ready, Hidden, Changed, Resized }

    public void Capture(Rectangle area, Bitmap frame)
    {
        if (area.Size != frame.Size || !Client.Contains(area))
            throw new ArgumentException("Confira a posição da janela do jogo.");
        using (var surface = Graphics.FromImage(frame))
            surface.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
    }

    public State Check(bool verifyStrip = false)
    {
        uint current;
        if (GetWindowThreadProcessId(window, out current) == 0 || current != pid) return State.Changed;
        if (IsIconic(window) || GetForegroundWindow() != window) return State.Hidden;
        if (GetWindowText(window, title, title.Capacity) != initialTitle.Length) return State.Changed;
        for (int i = 0; i < initialTitle.Length; i++)
            if (title[i] != initialTitle[i]) return State.Changed;
        Bounds now;
        if (!GetWindowRect(window, out now)) return State.Hidden;
        bool moved = now.Left != initial.Left || now.Top != initial.Top ||
            now.Right != initial.Right || now.Bottom != initial.Bottom;
        if (verifyStrip || moved)
        {
            Point origin = Point.Empty;
            Bounds client;
            if (!GetClientRect(window, out client) || !ClientToScreen(window, ref origin)) return State.Hidden;
            if (moved || origin != Client.Location || client.Right != Client.Width || client.Bottom != Client.Height)
            {
                if (!Automatic) return State.Changed;
                var next = new Rectangle(origin, new Size(client.Right, client.Bottom));
                if (!Fits(next) || !Screen.FromRectangle(next).Bounds.Contains(next)) return State.Hidden;
                Client = next;
                initial = now;
                TopStrip = new Rectangle(origin.X, origin.Y, next.Width, 48);
                Points(TopStrip, topChecks, 0);
                SetAreas(Rectangle.Empty, Rectangle.Empty);
                return State.Resized;
            }
            if (Covered(topChecks)) return State.Hidden;
        }
        if (Covered(checks)) return State.Hidden;
        return State.Ready;
    }

    // Uma sobreposição pequena ainda pode passar entre os nove pontos de cada área.
    bool Covered(Point[] points)
    {
        foreach (Point p in points)
        {
            IntPtr hit = WindowFromPoint(p);
            if (hit != window && (hit == IntPtr.Zero || GetAncestor(hit, 2) != window)) return true;
        }
        return false;
    }
}
