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

    public AreaPicker()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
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
            if (e.KeyCode == Keys.Enter && second && !dragging) DialogResult = DialogResult.OK;
        };
        Deactivate += (s, e) => { if (Visible && DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel; };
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
        if (ValidBox())
        {
            if (second)
            {
                LogArea = RectangleToScreen(box);
                DialogResult = DialogResult.OK;
                return;
            }
            Area = RectangleToScreen(box);
            second = true;
        }
        box = Rectangle.Empty;
        Invalidate();
    }

    bool ValidBox() { return second ? Target.AcceptsLog(box.Size) : Target.Accepts(box.Size); }

    protected override void OnPaint(PaintEventArgs e)
    {
        string text = second
            ? "2 de 2   •   Marque as últimas linhas do Server Log (200–1200 × 24–180 px).   Enter para pular.   Esc cancela."
            : "1 de 2   •   Marque as palavras amarelas da magia (85–800 × 30–400 px).    Esc cancela.";
        foreach (var screen in Screen.AllScreens)
        {
            var area = RectangleToClient(screen.WorkingArea);
            var label = new Rectangle(area.X + 10, area.Y + 32, area.Width - 20, 80);
            TextRenderer.DrawText(e.Graphics, text, tip, label, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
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
    readonly Bounds initial;
    readonly Point[] checks;
    readonly StringBuilder title = new StringBuilder(256);
    readonly string initialTitle;
    public readonly Rectangle Area, LogArea, TopStrip;

    public static bool Accepts(Size size)
    {
        return size.Width >= 85 && size.Width <= 800 && size.Height >= 30 && size.Height <= 400;
    }

    public static IntPtr Foreground() { return GetForegroundWindow(); }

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

    public Target(IntPtr selected, Rectangle area, Rectangle log)
    {
        if (!Accepts(area.Size) || (!log.IsEmpty && !AcceptsLog(log.Size)))
            throw new ArgumentException("Marque novamente as áreas de leitura.");
        window = selected;
        Area = area;
        LogArea = log;
        GetWindowText(window, title, title.Capacity);
        initialTitle = title.ToString();
        Bounds client;
        Point origin = Point.Empty;
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out pid) == 0 ||
            pid == OwnId() || !InGame(initialTitle) || !GetWindowRect(window, out initial) ||
            !GetClientRect(window, out client) || !ClientToScreen(window, ref origin))
            throw new ArgumentException("Entre com o personagem e deixe o cliente do RubinOT em primeiro plano.");
        var bounds = new Rectangle(origin, new Size(client.Right, client.Bottom));
        TopStrip = new Rectangle(origin.X, origin.Y, client.Right, 48);
        var monitor = Screen.FromRectangle(area).Bounds;
        if (client.Right < 320 || client.Right > 8192 || !bounds.Contains(area) ||
            !monitor.Contains(area) || !monitor.Contains(TopStrip) ||
            (!log.IsEmpty && (!bounds.Contains(log) || !monitor.Contains(log))))
            throw new ArgumentException("Deixe o jogo em um monitor e marque as áreas dentro da janela.");
        checks = new Point[log.IsEmpty ? 9 : 18];
        Points(area, 0);
        if (!log.IsEmpty) Points(log, 9);
    }

    void Points(Rectangle area, int i)
    {
        foreach (int x in new[] { 1, area.Width / 2, area.Width - 2 })
            foreach (int y in new[] { 1, area.Height / 2, area.Height - 2 })
                checks[i++] = new Point(area.X + x, area.Y + y);
    }

    static int OwnId()
    {
        using (var self = Process.GetCurrentProcess()) return self.Id;
    }

    public enum State { Ready, Hidden, Changed }

    public void Capture(Rectangle area, Bitmap frame)
    {
        using (var surface = Graphics.FromImage(frame))
            surface.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
    }

    public State Check()
    {
        uint current;
        if (GetWindowThreadProcessId(window, out current) == 0 || current != pid) return State.Changed;
        if (IsIconic(window) || GetForegroundWindow() != window) return State.Hidden;
        if (GetWindowText(window, title, title.Capacity) != initialTitle.Length) return State.Changed;
        for (int i = 0; i < initialTitle.Length; i++)
            if (title[i] != initialTitle[i]) return State.Changed;
        Bounds now;
        if (!GetWindowRect(window, out now) || now.Left != initial.Left || now.Top != initial.Top ||
            now.Right != initial.Right || now.Bottom != initial.Bottom) return State.Changed;
        // Amostragem de nove pontos. Uma sobreposição pequena pode passar entre eles.
        foreach (Point p in checks)
            if (GetAncestor(WindowFromPoint(p), 2) != window) return State.Hidden;
        return State.Ready;
    }
}
