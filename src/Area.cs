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
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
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
        Area = RectangleToScreen(box);
        DialogResult = DialogResult.OK;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        const string text = "Arraste para marcar as palavras amarelas da magia.     Esc para cancelar";
        foreach (var screen in Screen.AllScreens)
        {
            var area = RectangleToClient(screen.WorkingArea);
            var label = new Rectangle(area.X + 10, area.Y + 32, area.Width - 20, 80);
            TextRenderer.DrawText(e.Graphics, text, tip, label, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
        if (!dragging) return;
        var color = Target.Accepts(box.Size) ? Color.Aquamarine : Color.Orange;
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
    static extern int GetClassName(IntPtr window, StringBuilder buffer, int size);

    readonly IntPtr window;
    readonly uint pid;
    readonly Bounds initial;
    readonly Point[] checks = new Point[9];
    public readonly Rectangle Area;

    public static bool Accepts(Size size)
    {
        return size.Width >= 85 && size.Width <= 800 && size.Height >= 30 && size.Height <= 400;
    }

    public static IntPtr Foreground() { return GetForegroundWindow(); }

    public Target(IntPtr selected, Rectangle area)
    {
        if (!Accepts(area.Size))
            throw new ArgumentException("Marque uma área de 85 a 800 px de largura e 30 a 400 px de altura.");
        window = selected;
        Area = area;
        var name = new StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out pid) == 0 ||
            pid == OwnId() || name.ToString() == "Progman" ||
            name.ToString() == "WorkerW" || name.ToString().StartsWith("Shell_", StringComparison.Ordinal) ||
            !GetWindowRect(window, out initial) ||
            !Rectangle.FromLTRB(initial.Left, initial.Top, initial.Right, initial.Bottom).Contains(area) ||
            !Screen.FromRectangle(area).Bounds.Contains(area))
            throw new ArgumentException("Deixe o jogo em primeiro plano e marque uma área dentro da janela.");

        int i = 0;
        foreach (int x in new[] { 1, area.Width / 2, area.Width - 2 })
            foreach (int y in new[] { 1, area.Height / 2, area.Height - 2 })
                checks[i++] = new Point(area.X + x, area.Y + y);
    }

    static int OwnId()
    {
        using (var self = Process.GetCurrentProcess()) return self.Id;
    }

    public enum State { Ready, Hidden, Changed }

    public void Capture(Bitmap frame)
    {
        using (var surface = Graphics.FromImage(frame))
            surface.CopyFromScreen(Area.Location, Point.Empty, Area.Size, CopyPixelOperation.SourceCopy);
    }

    public State Check()
    {
        uint current;
        if (GetWindowThreadProcessId(window, out current) == 0 || current != pid) return State.Changed;
        if (IsIconic(window) || GetForegroundWindow() != window) return State.Hidden;
        Bounds now;
        if (!GetWindowRect(window, out now) || now.Left != initial.Left || now.Top != initial.Top ||
            now.Right != initial.Right || now.Bottom != initial.Bottom) return State.Changed;
        // Amostragem de nove pontos. Uma sobreposição pequena pode passar entre eles.
        foreach (Point p in checks)
            if (GetAncestor(WindowFromPoint(p), 2) != window) return State.Hidden;
        return State.Ready;
    }
}
