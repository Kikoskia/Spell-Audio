using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Spell Audio")]
[assembly: AssemblyProduct("Spell Audio")]
[assembly: AssemblyDescription("Música e efeitos sonoros locais para o RubinOT")]
[assembly: AssemblyVersion("1.2.0.0")]

static class App
{
    [STAThread]
    static void Main()
    {
        bool first;
        using (var instance = new Mutex(true, @"Local\SpellAudio.Desktop", out first))
        {
            if (!first)
            {
                MessageBox.Show("O Spell Audio já está aberto. Confira a barra de tarefas.", "Spell Audio");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow());
        }
    }
}

// O único dado persistido pelo app é a pasta escolhida pelo usuário.
static class Preferences
{
    static string FileName
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SpellAudio", "pasta.txt");
        }
    }

    public static string Read()
    {
        try
        {
            var file = new FileInfo(FileName);
            if (file.Directory != null && file.Directory.Exists &&
                (file.Directory.Attributes & FileAttributes.ReparsePoint) == 0 &&
                file.Exists && file.Length <= 4096 && (file.Attributes & FileAttributes.ReparsePoint) == 0)
                return File.ReadAllText(file.FullName, Encoding.UTF8).Trim();
        }
        catch (Exception) { } // A detecção automática continua disponível.
        return null;
    }

    public static bool Save(string path)
    {
        string temp = null;
        try
        {
            string folder = Path.GetDirectoryName(FileName);
            if ((Directory.CreateDirectory(folder).Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            string candidate = Path.Combine(folder, Path.GetRandomFileName());
            using (var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temp = candidate;
                using (var writer = new StreamWriter(stream, Encoding.UTF8)) writer.Write(path);
            }
            if (File.Exists(FileName))
            {
                if ((File.GetAttributes(FileName) & FileAttributes.ReparsePoint) != 0) return false;
                File.Replace(temp, FileName, null);
            }
            else File.Move(temp, FileName);
            temp = null;
            return true;
        }
        catch (Exception) { return false; }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch (Exception) { }
        }
    }
}

sealed partial class MainWindow : Form
{
    SoundBus audio, warming;
    Catalog catalog;
    CastMonitor monitor;
    bool preparing, selecting, supportsOcr, closing;
    string readyText, readyHelp;

    public MainWindow()
    {
        LayoutWindow();
        pick.Click += ChooseDirectory;
        start.Click += Begin;
        stop.Click += (s, e) => Stop(null);
        FormClosing += (s, e) =>
        {
            closing = true;
            if (warming != null) warming.Dispose();
            if (monitor != null) monitor.Dispose();
            if (audio != null) audio.Dispose();
        };
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await Prepare(Preferences.Read(), false);
    }

    static Catalog FindInstallation(string saved)
    {
        string automatic = Catalog.DefaultFolder();
        if (!string.IsNullOrWhiteSpace(saved) &&
            !string.Equals(saved, automatic, StringComparison.OrdinalIgnoreCase))
        {
            try { return new Catalog(saved); }
            catch (IOException) { }
            catch (InvalidDataException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
        }
        return new Catalog(automatic);
    }

    void SetControls()
    {
        bool idle = monitor == null && !selecting && !closing;
        pick.Enabled = idle && !preparing;
        start.Enabled = idle && !preparing && audio != null && audio.Fast;
        stop.Enabled = monitor != null && !closing;
    }

    async void ChooseDirectory(object sender, EventArgs args)
    {
        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = "Escolha a pasta do Tibia ou a subpasta sounds.";
            dialog.ShowNewFolderButton = false;
            if (catalog != null) dialog.SelectedPath = catalog.Folder;
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await Prepare(dialog.SelectedPath, true);
        }
    }

    async Task<bool> Prepare(string path, bool remember)
    {
        preparing = true;
        SetControls();
        State("Preparando", "Procurando os sons do Tibia…", "A leitura da tela está desligada.", Tone.Working);
        SoundBus candidate = null;
        try
        {
            var next = await Task.Run(() => remember ? new Catalog(path) : FindInstallation(path));
            if (closing) return false;
            ShowPath(next.Folder);
            warming = candidate = new SoundBus();
            var player = candidate;
            var warm = Task.Run(() => player.Warm(next));
            bool ocr = await Task.Run(() =>
            {
                try { Sight.Setup(); return true; }
                catch (Exception) { return false; }
            });
            while (!warm.IsCompleted)
            {
                if (closing) return false;
                headline.Text = player.Total > 0
                    ? string.Format("Carregando sons na memória • {0} de {1}", player.Cached, player.Total)
                    : "Preparando a saída de áudio…";
                await Task.WhenAny(warm, Task.Delay(100));
            }
            await warm;
            if (closing) return false;
            if (!player.Fast) { Fail(player.Error); return false; }
            if (audio != null) audio.Dispose();
            audio = candidate;
            candidate = null;
            catalog = next;
            supportsOcr = ocr;
            bool saved = !remember || Preferences.Save(next.Folder);
            int count = next.All.Count(c => audio.HasSound(c));
            readyText = string.Format("{0} magias • {1} músicas • {2} efeitos no catálogo",
                count, next.Music.Length, next.Effects.Count);
            readyHelp = "Entre com o personagem e deixe as barras de vida e mana visíveis no topo. O Server Log é opcional.";
            if (audio.Cached < audio.Total)
                readyHelp = string.Format("O Windows carregou {0} dos {1} arquivos de áudio.", audio.Cached, audio.Total);
            if (!saved) readyHelp = "A pasta funciona, mas o Windows não salvou a preferência.";
            if (!ocr)
            {
                readyText = "Reconhecimento limitado";
                readyHelp = "Sem OCR, o Server Log fica desativado. Música, barra de vida e oito padrões de magia continuam disponíveis.";
            }
            Ready();
            audio.PrepareCombat(next);
            return true;
        }
        catch (InvalidDataException ex) { Fail(ex.Message); }
        catch (DirectoryNotFoundException) { Fail("Selecione a pasta do Tibia ou a subpasta sounds no seu computador."); }
        catch (Exception) { Fail("Confira as permissões da pasta e a saída de áudio do Windows."); }
        finally
        {
            warming = null;
            if (candidate != null) candidate.Dispose();
            preparing = false;
            if (!closing) SetControls();
        }
        return false;
    }

    void Ready()
    {
        State("Pronto", readyText, readyHelp, Tone.Ready);
    }

    void Fail(string message)
    {
        if (closing) return;
        ShowPath(catalog == null ? null : catalog.Folder);
        bool kept = audio != null && audio.Fast;
        State("Atenção", kept ? "A pasta anterior continua em uso" : "Verifique a instalação",
            message, Tone.Warning);
        SetControls();
    }

    async void Begin(object sender, EventArgs e)
    {
        if (monitor != null || selecting || preparing || audio == null || closing) return;
        if (!audio.Fast) { Fail(audio.Error); return; }
        string consent =
            "Use o Spell Audio no RubinOT somente com autorização da equipe.\n\n" +
            "Entre no jogo antes de iniciar. O app confere o título da janela e os 48 pixels do topo para detectar as barras de vida e mana. " +
            "Magias de outros jogadores também podem acionar sons. Não inclua chats ou dados pessoais.\n\n" +
            "Ao confirmar, você terá 3 segundos para trazer o jogo para a frente. " +
            "Marque as palavras amarelas das magias. " +
            (supportsOcr ? "Depois marque as últimas linhas do Server Log com o horário. " :
                "Sem OCR do Windows, o Server Log fica desativado. ") +
            "Use Enter para pular cada área ou Esc para cancelar. Se pular todas, ficam a música e o efeito de perda de vida.\n\n" +
            "Você tem autorização e quer iniciar?";
        if (MessageBox.Show(this, consent, "Iniciar leitura da tela", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        selecting = true;
        SetControls();
        try
        {
            Hide();
            await Task.Delay(3000);
            if (closing) return;
            var window = Target.Foreground();
            Rectangle area, log;
            using (var picker = new AreaPicker(window.Client, supportsOcr))
            {
                if (picker.ShowDialog() != DialogResult.OK) { Ready(); return; }
                area = picker.Area;
                log = picker.LogArea;
            }
            if (closing) return;
            var target = window.WithAreas(area, log);
            var events = new Events();
            if (!log.IsEmpty) await Task.Run(() => events.Load(catalog));
            if (closing) return;
            monitor = new CastMonitor(target, catalog, audio, events, supportsOcr, Paused, Stop);
            State("Aguardando", "Conferindo as barras de vida e mana", "O áudio fica desligado até o app reconhecer a interface do jogo.", Tone.Working);
        }
        catch (InvalidDataException ex) { Stop(ex.Message); }
        catch (ArgumentException ex) { Stop(ex.Message); }
        catch (Exception) { Stop("Não foi possível iniciar a leitura. Confira a área e tente de novo."); }
        finally
        {
            selecting = false;
            if (!closing)
            {
                SetControls();
                WindowState = monitor == null ? FormWindowState.Normal : FormWindowState.Minimized;
                Show();
            }
        }
    }

    void Paused(bool paused)
    {
        if (paused && monitor != null && !string.IsNullOrEmpty(monitor.Warning))
            State("Pausado", "Áudio em pausa. Confira a sessão.", monitor.Warning, Tone.Warning);
        else if (paused)
            State("Pausado", "Áudio em pausa", "Volte ao jogo e deixe as áreas marcadas e as barras superiores de vida e mana visíveis.", Tone.Working);
        else if (monitor != null && !string.IsNullOrEmpty(monitor.Warning))
            State("Atenção", "Áudio ativo com limitações", monitor.Warning, Tone.Warning);
        else
            State("Ativo", "Áudio do jogo ativo", "Para encerrar a leitura, a música e os efeitos, clique em Parar.", Tone.Ready);
    }

    void Stop(string reason)
    {
        if (monitor != null) monitor.Dispose();
        monitor = null;
        if (audio != null) audio.Stop();
        if (closing) return;
        if (audio != null && !audio.Fast) reason = audio.Error;
        if (string.IsNullOrEmpty(reason)) Ready();
        else State("Parado", "Leitura interrompida", reason, Tone.Warning);
        SetControls();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
    }
}
