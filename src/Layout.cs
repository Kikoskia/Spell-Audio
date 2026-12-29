using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed partial class MainWindow
{
    enum Tone { Ready, Working, Warning }
    static readonly Color Ink = Color.FromArgb(20, 39, 54);
    static readonly Color TextGray = Color.FromArgb(73, 94, 110);
    static readonly Color Teal = Color.FromArgb(0, 105, 94);
    static readonly Color Mint = Color.FromArgb(99, 238, 198);
    static readonly Color Line = Color.FromArgb(207, 220, 224);
    static readonly Color Gold = Color.FromArgb(255, 206, 117);
    Label pathLabel, headline, hint, cache;
    Button pick, start, stop;
    readonly ToolTip paths = new ToolTip();
    float scale;
    string status = "Abrindo";
    Color statusColor = Mint;

    int Px(int n) { return (int)Math.Round(n * scale); }

    Rectangle Box(int x, int y, int width, int height)
    {
        return new Rectangle(Px(x), Px(y), Px(width), Px(height));
    }

    Font Face(int size, bool bold)
    {
        return new Font(bold ? "Segoe UI Semibold" : "Segoe UI", Px(size), GraphicsUnit.Pixel);
    }

    Label Caption(string text, Rectangle box, int size, bool bold, Color color)
    {
        var label = new Label {
            AutoSize = false, Text = text, Bounds = box, Font = Face(size, bold),
            ForeColor = color, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft
        };
        Controls.Add(label);
        return label;
    }

    Button ActionButton(string text, Rectangle box, bool primary, int fontSize)
    {
        var button = new Button {
            Text = text, Bounds = box, Font = Face(fontSize, true), FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Teal : Color.White, ForeColor = primary ? Color.White : Ink,
            UseVisualStyleBackColor = false, Cursor = Cursors.Hand, TabIndex = Controls.Count
        };
        button.FlatAppearance.BorderColor = primary ? Teal : Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 89, 81) : Color.FromArgb(239, 246, 245);
        button.EnabledChanged += (s, e) =>
        {
            button.BackColor = !button.Enabled ? Color.FromArgb(237, 241, 243) : primary ? Teal : Color.White;
            button.FlatAppearance.BorderColor = primary && button.Enabled ? Teal : Line;
        };
        Controls.Add(button);
        return button;
    }

    void LayoutWindow()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Spell Audio";
        BackColor = Color.White;
        DoubleBuffered = true;
        using (var g = CreateGraphics()) scale = g.DpiX / 96f;
        ClientSize = new Size(Px(528), Px(378));
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        Caption("Pasta do Tibia", Box(24, 103, 316, 24), 15, true, Ink);
        pathLabel = Caption("Procurando a instalação…", Box(24, 128, 318, 24), 14, false, TextGray);
        pathLabel.AutoEllipsis = true;
        pick = ActionButton("Escolher pasta", Box(355, 107, 147, 42), false, 14);
        headline = Caption("Preparando o áudio…", Box(24, 184, 480, 28), 17, true, Ink);
        hint = Caption("A leitura da tela está desligada.", Box(24, 216, 480, 44), 14, false, TextGray);
        hint.TextAlign = ContentAlignment.TopLeft;

        cache = Caption("Aguardando o catálogo", Box(24, 261, 480, 26), 14, true, Teal);
        start = ActionButton("Iniciar", Box(26, 306, 230, 46), true, 16);
        stop = ActionButton("Parar", Box(272, 306, 230, 46), false, 16);
        pick.Enabled = start.Enabled = stop.Enabled = false;
        FormClosed += (s, e) => paths.Dispose();
    }

    void State(string name, string title, string detail, Tone tone)
    {
        status = name;
        statusColor = tone == Tone.Ready ? Mint : tone == Tone.Warning ? Gold : Color.FromArgb(191, 216, 235);
        headline.Text = title;
        headline.ForeColor = tone == Tone.Warning ? Color.FromArgb(143, 76, 9) : Ink;
        hint.Text = detail;
        hint.AutoEllipsis = true;
        paths.SetToolTip(hint, detail);
        Invalidate(Box(320, 0, 208, 84));
    }

    internal void ShowPath(string folder)
    {
        string display = folder ?? "Nenhuma pasta selecionada";
        if (folder != null)
        {
            while (display.Length > 15 && TextRenderer.MeasureText(display, pathLabel.Font).Width > pathLabel.Width)
                display = display.Substring(0, 3) + "…" + display.Substring(5);
        }
        pathLabel.Text = display;
        paths.SetToolTip(pathLabel, folder);
        pathLabel.AccessibleDescription = folder;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (scale <= 0) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Ink)) g.FillRectangle(bg, Box(0, 0, 528, 84));
        using (var wave = new Pen(Mint, Px(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            int[] heights = { 4, 12, 19, 8, 14, 5 };
            for (int i = 0; i < heights.Length; i++)
            {
                int x = Px(29 + i * 7);
                g.DrawLine(wave, x, Px(42 - heights[i]), x, Px(42 + heights[i]));
            }
        }
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        using (var title = Face(25, true))
            TextRenderer.DrawText(g, "Spell Audio", title, Box(85, 12, 224, 36), Color.White, Ink, flags);
        using (var small = Face(14, false))
            TextRenderer.DrawText(g, "Músicas e efeitos sonoros  •  2.0.1", small, Box(86, 46, 250, 24),
                Color.FromArgb(198, 219, 226), Ink, flags);
        using (var label = Face(14, true))
        using (var dot = new SolidBrush(statusColor))
        {
            int width = TextRenderer.MeasureText(g, status, label, Size.Empty, flags).Width;
            g.FillEllipse(dot, Px(502 - 17) - width, Px(38), Px(8), Px(8));
            TextRenderer.DrawText(g, status, label, new Rectangle(Px(502) - width, Px(27), width + 3, Px(30)),
                statusColor, Ink, flags);
        }
        using (var line = new Pen(Line)) g.DrawLine(line, Px(26), Px(169), Px(502), Px(169));
    }
}

sealed class StartOptions : Form
{
    readonly CheckBox manual = new CheckBox(), remember = new CheckBox();
    public bool Manual { get { return manual.Checked; } }
    public bool Remember { get { return remember.Enabled && remember.Checked; } }

    public StartOptions(bool ocr)
    {
        Text = "Iniciar o Spell Audio";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(20, 39, 54);
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(534, 385);
        Controls.Add(new Label { Text = "Use somente com autorização do RubinOT",
            Bounds = new Rectangle(22, 16, 492, 32), Font = new Font("Segoe UI Semibold", 14) });
        Controls.Add(new Label { Bounds = new Rectangle(22, 55, 491, 143),
            Text = "Entre com o personagem antes de iniciar. Após confirmar, você terá 3 segundos para voltar ao jogo.\n\n" +
            "O modo automático lê a janela do jogo para localizar as áreas. Chats e dados pessoais podem aparecer na captura. " +
            "O processamento é local, sem salvar imagens ou conversas. O áudio pode incluir ações de outros jogadores." });
        manual.Text = ocr ? "Marcar só as áreas de magia e log manualmente" : "Marcar só a área de magia manualmente";
        manual.Bounds = new Rectangle(24, 200, 487, 28);
        remember.Text = "Lembrar espécies por personagem neste computador";
        remember.Bounds = new Rectangle(24, 231, 487, 28);
        remember.Enabled = ocr;
        Controls.AddRange(new Control[] { manual, remember });
        Controls.Add(new Label { Bounds = new Rectangle(23, 265, 492, 52),
            ForeColor = Color.FromArgb(73, 94, 110),
            Text = ocr ? "Com o histórico ativo, o primeiro saque detectado por espécie gera um alerta. Só são salvos identificadores locais." :
                "OCR indisponível. O app não vai ler mensagens nem salvar o histórico." });
        var cancel = new Button { Text = "Cancelar", Bounds = new Rectangle(125, 324, 113, 40),
            DialogResult = DialogResult.Cancel, TabIndex = 0 };
        var confirm = new Button { Text = "Tenho autorização e quero iniciar", Bounds = new Rectangle(248, 324, 262, 40),
            DialogResult = DialogResult.OK, BackColor = Color.FromArgb(0, 105, 94), ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat, TabIndex = 3 };
        manual.TabIndex = 1;
        remember.TabIndex = 2;
        Controls.AddRange(new Control[] { cancel, confirm });
        // O tamanho da fonte em pontos já acompanha o DPI. Escale só a geometria.
        using (var g = CreateGraphics())
        {
            float scale = g.DpiX / 96f;
            ClientSize = new Size((int)Math.Round(534 * scale), (int)Math.Round(385 * scale));
            foreach (Control control in Controls)
            {
                var r = control.Bounds;
                control.Bounds = Rectangle.Round(new RectangleF(r.X * scale, r.Y * scale,
                    r.Width * scale, r.Height * scale));
            }
        }
        CancelButton = cancel;
        ActiveControl = cancel;
    }
}
