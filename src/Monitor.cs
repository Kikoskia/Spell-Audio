using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;

// O mesmo texto costuma ficar visível por vários quadros.
sealed class CueFilter
{
    readonly Dictionary<int, double> seen = new Dictionary<int, double>();
    readonly Dictionary<int, double> played = new Dictionary<int, double>();

    public bool Fresh(Cue cue, double seconds)
    {
        double last;
        bool gone = !seen.TryGetValue(cue.Id, out last) || seconds - last >= .42;
        seen[cue.Id] = seconds;
        if (!gone || (played.TryGetValue(cue.Id, out last) && seconds - last < cue.Cooldown)) return false;
        played[cue.Id] = seconds;
        return true;
    }
}

// Todos os métodos que alteram a sessão rodam na thread da interface.
// O OCR recebe só uma cópia da máscara binária, nunca o bitmap da área.
sealed class CastMonitor : IDisposable
{
    readonly Target target;
    readonly Catalog catalog;
    readonly SoundBus audio;
    readonly Pulse timer;
    readonly CueFilter filter = new CueFilter();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly int width, height;
    readonly bool supportsOcr;
    readonly Events events;
    readonly GameGate gate = new GameGate();
    readonly LogReader reader;
    readonly Music music;
    Music ambient;
    readonly Random variation = new Random();
    readonly Bitmap strip;
    Bitmap logFrame;
    byte[] logMask;
    bool readingLog, wasActive;
    int generation;
    double nextHud, nextLog;
    readonly Action<bool> onPause;
    readonly Action<string> onError;
    Bitmap frame;
    byte[] pixels, mask, previous;
    List<Cue> matches;
    bool stopped, paused, scanning, pending;
    double nextOcr, ocrStarted;
    int session;

    public static int PollInterval(Size size) { return size.Width * size.Height <= 90000 ? 4 : 8; }

    public CastMonitor(Target target, Catalog catalog, SoundBus audio, Events events, bool supportsOcr,
        Action<bool> onPause, Action<string> onError)
    {
        this.target = target;
        this.catalog = catalog;
        this.audio = audio;
        this.events = events;
        events.Reset();
        music = new Music(catalog.Music);
        strip = new Bitmap(target.TopStrip.Width, target.TopStrip.Height, PixelFormat.Format32bppArgb);
        if (supportsOcr && !target.LogArea.IsEmpty) reader = new LogReader();
        this.supportsOcr = supportsOcr;
        this.onPause = onPause;
        this.onError = onError;
        width = target.Area.Width;
        height = target.Area.Height;
        timer = new Pulse(Tick);
        timer.Interval = PollInterval(target.Area.Size);
    }

    void Release()
    {
        gate.Observe(false, 0);
        generation++;
        music.Stop();
        if (ambient != null) { ambient.Dispose(); ambient = null; }
        if (logFrame != null) { logFrame.Dispose(); logFrame = null; }
        if (reader != null) reader.Clear();
        using (var g = Graphics.FromImage(strip)) g.Clear(Color.Black);
        logMask = null;
        nextHud = nextLog = 0;
        events.Reset();
        session++;
        if (frame != null) frame.Dispose();
        frame = null;
        mask = pixels = previous = null;
        matches = null;
        pending = false;
        nextOcr = 0;
        audio.Stop();
    }

    bool Visible()
    {
        if (stopped) return false;
        switch (target.Check())
        {
            case Target.State.Changed:
                onError("A janela ou o personagem mudou. Inicie de novo depois de entrar no jogo.");
                return false;
            case Target.State.Hidden:
                Pause();
                return false;
            default:
                return true;
        }
    }

    void Pause()
    {
        gate.Observe(false, 0);
        if (paused) return;
        paused = true;
        timer.Interval = 80;
        Release();
        onPause(true);
    }

    bool Ready()
    {
        if (!Visible()) return false;
        double now = clock.Elapsed.TotalSeconds;
        if (now < nextHud) return gate.Active;
        nextHud = now + .04;
        target.Capture(target.TopStrip, strip);
        if (!Visible()) return false;
        var hud = Hud.Read(strip);
        if (!hud.Valid)
        {
            Pause();
            return false;
        }
        if (!gate.Observe(true, now)) return false;
        if (paused || !wasActive)
        {
            audio.Start();
            if (!audio.Fast) { onError(audio.Error); return false; }
            paused = false;
            wasActive = true;
            timer.Interval = PollInterval(target.Area.Size);
            music.Start();
            onPause(false);
        }
        int id = events.Health(hud.Health, now);
        if (id != 0) Effect(id);
        return true;
    }

    void Effect(int id)
    {
        if (!gate.Active || stopped || paused) return;
        string stream;
        if (id < 0)
        {
            if (!catalog.LocalClips.TryGetValue(-id, out stream)) return;
        }
        else
        {
            Cue cue;
            if (!catalog.Effects.TryGetValue(id, out cue)) return;
            if (!audio.StreamInstead(cue)) { audio.PlayEffect(cue); return; }
            stream = cue.Paths[variation.Next(cue.Paths.Length)];
        }
        if (ambient != null) ambient.Dispose();
        ambient = new Music(new[] { stream }, false, true);
        ambient.Start();
    }

    void CheckLog()
    {
        double now = clock.Elapsed.TotalSeconds;
        if (reader == null || readingLog || now < nextLog) return;
        nextLog = now + .085;
        var box = target.LogArea;
        if (logFrame == null) logFrame = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppArgb);
        target.Capture(box, logFrame);
        if (!Visible()) return;
        var current = reader.Mask(logFrame);
        if (SameMask(logMask, current)) return;
        logMask = (byte[])current.Clone();
        ReadLog(logMask, generation);
    }

    async void ReadLog(byte[] snapshot, int token)
    {
        readingLog = true;
        var area = target.LogArea;
        try
        {
            var lines = await Task.Run(() => reader.Read(snapshot, area.Width, area.Height));
            if (stopped || token != generation || !Ready()) return;
            foreach (int id in events.Observe(lines, clock.Elapsed.TotalSeconds)) Effect(id);
        }
        catch (Exception)
        {
            if (!stopped && token == generation) onError("Não foi possível ler o Server Log. Confira o OCR do Windows.");
        }
        finally { readingLog = false; }
    }

    void Tick()
    {
        try
        {
            if (!audio.Fast) { onError(audio.Error); return; }
            if (!Ready()) return;
            if (scanning && clock.Elapsed.TotalSeconds - ocrStarted > 3)
            {
                onError("O OCR do Windows demorou demais. Confira o idioma instalado e reinicie o app.");
                return;
            }
            if (frame == null)
            {
                frame = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                pixels = new byte[width * height * 4];
                mask = new byte[width * height];
                previous = new byte[width * height];
            }
            target.Capture(target.Area, frame);
            if (!Visible()) return;
            var swap = previous;
            previous = mask;
            mask = swap;
            int count;
            Sight.Filter(frame, new Rectangle(Point.Empty, frame.Size), out count, pixels, mask);
            if (count < 45)
            {
                if (scanning) session++;
                matches = null;
                pending = false;
                nextOcr = 0;
                CheckLog();
                return;
            }
            if (!SameMask(mask, previous))
            {
                // Invalida o OCR em curso mesmo se a frase anterior reaparecer logo depois.
                if (scanning) session++;
                var words = Sight.FindShapes(mask, width, height);
                matches = words.Count == 0 ? null : catalog.Match(words);
                pending = supportsOcr && (matches == null || matches.Count == 0);
            }
            if (!pending)
            {
                Trigger();
                CheckLog();
                return;
            }
            double now = clock.Elapsed.TotalSeconds;
            if (!scanning && now >= nextOcr)
            {
                pending = false;
                ocrStarted = now;
                nextOcr = now + .045;
                Recognize((byte[])mask.Clone(), session);
            }
            CheckLog();
        }
        catch (Exception)
        {
            onError("A leitura falhou. Confira se a área está visível e se a captura é permitida.");
        }
    }

    internal static bool SameMask(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    async void Recognize(byte[] snapshot, int token)
    {
        scanning = true;
        try
        {
            var result = await Task.Run(async () => catalog.Match(await Sight.OcrOnly(snapshot, width, height)));
            if (stopped || token != session || !Ready() || !SameMask(mask, snapshot)) return;
            matches = result;
            pending = false;
            Trigger();
        }
        catch (Exception)
        {
            if (!stopped && token == session) onError("O OCR do Windows falhou. Confira o idioma instalado e reinicie o app.");
        }
        finally { scanning = false; }
    }

    void Trigger()
    {
        if (matches == null) return;
        double now = clock.Elapsed.TotalSeconds;
        foreach (var cue in matches)
            if (filter.Fresh(cue, now) && !audio.Play(cue)) audio.PlayEffect(cue);
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        timer.Dispose();
        Release();
        music.Dispose();
        strip.Dispose();
    }
}
