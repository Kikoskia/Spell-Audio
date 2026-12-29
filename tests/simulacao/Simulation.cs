using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

// Compilado à parte com Monitor, Events e Pulse reais. As classes abaixo
// substituem a captura, o OCR e as saídas de som. Nenhuma janela é capturada.
sealed class Target
{
    public enum State { Ready, Hidden, Changed }
    public State state = State.Ready;
    public readonly Rectangle TopStrip = new Rectangle(0, 0, 720, 48);
    public Rectangle Area = new Rectangle(0, 80, 140, 60), LogArea = Rectangle.Empty;
    public int spells, logs;
    public bool cover;
    public State Check(bool verifyStrip) { return state; }
    public void Capture(Rectangle box, Bitmap image)
    {
        if (state != State.Ready || box.IsEmpty) throw new Exception("Captura sem autorização.");
        if (box == TopStrip) return;
        if (box == Area) spells++;
        else if (box == LogArea) logs++;
        else throw new Exception("Área inesperada.");
        if (cover) state = State.Hidden;
    }
}

sealed class Hud
{
    public static bool valid;
    public static double hp = 1;
    public bool Valid { get { return valid; } }
    public double Health { get { return hp; } }
    public static Hud Read(Bitmap image) { return new Hud(); }
}

sealed class Cue
{
    public int Id;
    public string Words = "";
    public string[] Paths = new string[0];
    public double Cooldown = .8;
}

sealed class Catalog
{
    public Dictionary<int, Cue> Effects = new Dictionary<int, Cue>();
    public Dictionary<int, string> LocalClips = new Dictionary<int, string>();
    public string[] Music = new string[0];
    public List<Cue> Match(List<string> words)
    {
        return words.ConvertAll(s => new Cue { Id = int.Parse(s), Words = s });
    }
}

sealed class Music : IDisposable
{
    public string Error = "";
    public static bool playing;
    public Music(string[] paths, bool muted = false, bool once = false) { }
    public void Start() { playing = true; }
    public void Stop() { playing = false; }
    public void Dispose() { Stop(); }
}

sealed class SoundBus
{
    public bool Fast = true;
    public string Error = "Dispositivo indisponível";
    public bool active;
    public List<int> heard = new List<int>();
    public bool Play(Cue cue)
    {
        if (!active) throw new Exception("Som com a saída parada.");
        heard.Add(cue.Id);
        return true;
    }
    public void PlayEffect(Cue cue) { Play(cue); }
    public bool StreamInstead(Cue cue) { return false; }
    public void Start() { active = true; }
    public void Stop() { active = false; }
}

static class Sight
{
    public static byte value;
    public static volatile TaskCompletionSource<List<string>> wait;
    public static void Filter(Bitmap image, Rectangle rect, out int count, byte[] pixels, byte[] mask)
    {
        mask[0] = value;
        count = value == 0 ? 0 : 65;
    }
    public static List<string> FindShapes(byte[] mask, int w, int h)
    {
        return mask[0] >= 2 ? new List<string> { mask[0].ToString() } : new List<string>();
    }
    public static Task<List<string>> OcrOnly(byte[] mask, int w, int h)
    {
        wait = new TaskCompletionSource<List<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        return wait.Task;
    }
}

sealed class LogReader
{
    public static byte value;
    public static volatile TaskCompletionSource<List<string>> wait;
    public void Clear() { }
    public byte[] Mask(Bitmap image) { return new byte[] { value }; }
    public Task<List<string>> Read(byte[] input, int w, int h)
    {
        wait = new TaskCompletionSource<List<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        return wait.Task;
    }
}

static class Simulation
{
    static async Task Until(Func<bool> condition, string step)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 3500) throw new Exception("Tempo esgotado em " + step);
            await Task.Delay(8);
        }
    }

    static void Check(bool ok, string error) { if (!ok) throw new Exception(error); }

    [STAThread] static void Main()
    {
        Application.EnableVisualStyles();
        Application.Idle += Run;
        Application.Run();
    }

    static async void Run(object sender, EventArgs args)
    {
        Application.Idle -= Run;
        var target = new Target();
        var bus = new SoundBus();
        var book = new Catalog();
        foreach (int id in new[] { 12, 20, 2008 })
            book.Effects.Add(id, new Cue { Id = id });
        string reason = null;
        bool paused = false;
        CastMonitor monitor = null;
        Action<string> stop = error => { reason = error; monitor.Dispose(); };
        Func<CastMonitor> begin = () => new CastMonitor(target, book, bus, new Events(), true, p => paused = p, stop);
        try
        {
            monitor = begin();
            await Until(() => paused, "login");
            Check(!bus.active && !Music.playing && target.spells == 0, "Som ou leitura de magias no login.");
            Hud.valid = true;
            Sight.value = 2;
            await Until(() => bus.heard.Count == 1, "primeira magia");
            Check(Music.playing, "Sem música após confirmar o jogo.");
            Sight.value = 1;
            await Until(() => Sight.wait != null, "primeiro OCR");
            var old = Sight.wait;
            Sight.value = 3;
            await Until(() => bus.heard.Count == 2, "magia rápida durante o OCR");
            int frames = target.spells;
            Sight.value = 1;
            await Until(() => target.spells > frames, "volta da mesma máscara");
            old.SetResult(new List<string> { "9" });
            await Until(() => Sight.wait != old, "segundo OCR");
            Check(bus.heard.Count == 2, "Resultado de outra máscara aceito.");
            Sight.wait.SetResult(new List<string> { "5" });
            await Until(() => bus.heard.Count == 3, "magia reconhecida pelo OCR");
            Sight.value = 4;
            target.cover = true;
            await Until(() => paused, "perda do foco durante a captura");
            frames = target.spells;
            await Task.Delay(120);
            Check(!bus.active && !Music.playing && target.spells == frames && bus.heard.Count == 3, "Falha na pausa.");
            target.cover = false;
            target.state = Target.State.Ready;
            await Until(() => bus.heard.Count == 4, "retomada");
            Hud.valid = false;
            await Until(() => paused, "saída do jogo");
            Check(!Music.playing && !bus.active, "Som sem barras.");
            target.state = Target.State.Changed;
            await Until(() => reason != null, "troca de personagem");
            Check(reason.Contains("janela"), reason);

            reason = null;
            target = new Target { Area = Rectangle.Empty };
            Hud.valid = true;
            monitor = begin();
            await Until(() => bus.active, "modo sem áreas");
            Hud.hp = .8;
            await Until(() => bus.heard.Count == 5, "queda de vida");
            Check(target.spells == 0 && target.logs == 0, "O app leu uma área pulada.");
            monitor.Dispose();

            target.LogArea = new Rectangle(0, 300, 380, 70);
            monitor = begin();
            await Until(() => LogReader.wait != null, "referência do log");
            var batch = LogReader.wait;
            batch.SetResult(new List<string> { "10:20:00 Your attack missed." });
            LogReader.value++;
            await Until(() => LogReader.wait != batch, "leitura atrasada");
            batch = LogReader.wait;
            await Task.Delay(510);
            const string late = "10:20:01 Your attack missed.";
            batch.SetResult(new List<string> { late });
            LogReader.value++;
            await Until(() => LogReader.wait != batch, "nova mensagem");
            batch = LogReader.wait;
            batch.SetResult(new List<string> { late, "10:20:02 Your attack was blocked." });
            await Until(() => bus.heard.Count >= 6, "bloqueio");
            LogReader.value++;
            await Until(() => LogReader.wait != batch, "parada durante o OCR");
            monitor.Dispose();
            LogReader.wait.SetResult(new List<string> { "10:20:03 Your attack missed." });
            await Task.Delay(100);
            Check(reason == null && !bus.active && !Music.playing && target.spells == 0 &&
                string.Join(",", bus.heard) == "2,3,5,4,2008,20", "Som ausente, repetido ou atrasado.");
            target = new Target();
            Sight.value = 1;
            old = Sight.wait;
            monitor = begin();
            await Until(() => Sight.wait != old, "falha simulada do OCR");
            Sight.wait.SetException(new InvalidOperationException("Falha simulada."));
            await Until(() => monitor.Warning != null, "aviso de OCR");
            Sight.value = 7;
            await Until(() => bus.heard.Count == 7, "padrões rápidos sem OCR");
            Check(reason == null && Music.playing && bus.heard[6] == 7, "O OCR interrompeu o restante da sessão.");
            Console.WriteLine("Simulação de login, magias, pausa, perda de vida, log e parada concluída.");
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
        finally
        {
            if (monitor != null) monitor.Dispose();
            Application.ExitThread();
        }
    }
}
