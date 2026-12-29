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

    public void Reset()
    {
        seen.Clear();
        played.Clear();
    }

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
sealed partial class CastMonitor : IDisposable
{
    readonly Target target;
    readonly Catalog catalog;
    readonly SoundBus audio;
    readonly Pulse timer;
    readonly CueFilter filter = new CueFilter();
    readonly Stopwatch clock = Stopwatch.StartNew();
    int width, height;
    bool supportsOcr;
    readonly Events events;
    readonly GameGate gate = new GameGate();
    readonly LogReader reader;
    readonly Music music;
    readonly Music[] ambient = new Music[4];
    int ambientSlot;
    readonly Random variation = new Random();
    Bitmap strip;
    Bitmap logFrame;
    byte[] logMask;
    bool readingLog, wasActive, logDisabled;
    int generation;
    double nextHud, nextLog, logStarted;
    readonly Action<bool> onPause;
    readonly Action<string> onError;
    Bitmap frame;
    byte[] pixels, mask, previous, spellSnapshot;
    List<Cue> matches;
    bool stopped, paused, scanning, pending;
    double nextOcr, ocrStarted;
    int session;
    const double OcrTimeout = 3;
    internal static bool Timely(double age) { return age >= 0 && age <= .45; }

    public static int PollInterval(Size size)
    {
        if (size.IsEmpty) return 40;
        return size.Width * size.Height <= 90000 ? 4 : 8;
    }

    public string Warning { get; private set; }

    public CastMonitor(Target target, Catalog catalog, SoundBus audio, Events events, bool supportsOcr,
        Action<bool> onPause, Action<string> onError, References references = null)
    {
        this.target = target;
        this.catalog = catalog;
        this.audio = audio;
        this.events = events;
        events.Reset();
        music = new Music(catalog.Music);
        strip = new Bitmap(target.TopStrip.Width, target.TopStrip.Height, PixelFormat.Format32bppArgb);
        this.references = references ?? new References();
        if (supportsOcr && (target.Automatic || !target.LogArea.IsEmpty)) reader = new LogReader();
        this.supportsOcr = supportsOcr;
        this.onPause = onPause;
        this.onError = onError;
        width = target.Area.Width;
        height = target.Area.Height;
        timer = new Pulse(Tick);
        timer.Interval = 40;
    }

    void Release()
    {
        gate.Observe(false, 0);
        music.Stop();
        for (int i = 0; i < ambient.Length; i++)
            if (ambient[i] != null) { ambient[i].Dispose(); ambient[i] = null; }
        using (var g = Graphics.FromImage(strip)) g.Clear(Color.Black);
        nextHud = nextLayout = 0;
        ResetCrops();
        layout = null;
        if (target.Automatic) target.SetAreas(Rectangle.Empty, Rectangle.Empty);
        audio.Stop();
    }

    void ResetCrops(bool keepSpell = false)
    {
        generation++;
        ClearScene();
        if (logFrame != null) { logFrame.Dispose(); logFrame = null; }
        if (reader != null) reader.Clear();
        logMask = null;
        nextLog = 0;
        events.Reset();
        if (!keepSpell) filter.Reset();
        session++;
        if (frame != null) frame.Dispose();
        frame = null;
        mask = pixels = previous = spellSnapshot = null;
        matches = null;
        pending = false;
        nextOcr = 0;
    }

    bool Visible(bool verifyStrip = false)
    {
        if (stopped) return false;
        switch (target.Check(verifyStrip))
        {
            case Target.State.Resized:
                Pause();
                strip.Dispose();
                strip = new Bitmap(target.TopStrip.Width, target.TopStrip.Height, PixelFormat.Format32bppArgb);
                return false;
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
        double now = clock.Elapsed.TotalSeconds;
        if (nextHud > 0 && now - nextHud > .45) { Pause(); nextHud = 0; }
        if (!Visible(now >= nextHud)) return false;
        if (now < nextHud) return gate.Active;
        nextHud = now + .04;
        target.Capture(target.TopStrip, strip);
        if (!Visible(true)) return false;
        var hud = Hud.Read(strip);
        if (!hud.Valid || !Timely(clock.Elapsed.TotalSeconds - now))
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
            SyncMusic();
            music.Start();
            onPause(false);
        }
        if (!string.IsNullOrEmpty(music.Error)) Warn("Música indisponível.");
        if (events.HistoryUnavailable) Warn("Histórico local indisponível.");
        int id = events.Health(hud.Health, now);
        if (id != 0) Effect(id);
        return true;
    }

    void Effect(int id, float pan = 0, bool visual = false)
    {
        if (!gate.Active || stopped || paused) return;
        string[] paths;
        if (id < 0)
        {
            string stream;
            if (!catalog.LocalClips.TryGetValue(-id, out stream)) return;
            paths = new[] { stream };
        }
        else
        {
            Cue cue;
            if (!catalog.Effects.TryGetValue(id, out cue)) return;
            paths = cue.Paths;
        }
        if (!impacts.Allow(id, visual, clock.Elapsed.TotalSeconds) || audio.Effect(id, paths, pan)) return;
        if (paths.Length == 0) return;
        int slot = ambientSlot;
        ambientSlot = (slot + 1) % ambient.Length;
        if (ambient[slot] != null) ambient[slot].Dispose();
        ambient[slot] = new Music(new[] { paths[variation.Next(paths.Length)] }, false, true);
        ambient[slot].Start();
    }

    void CheckLog()
    {
        double now = clock.Elapsed.TotalSeconds;
        if (reader == null || logDisabled || readingLog || now < nextLog || target.LogArea.IsEmpty) return;
        nextLog = now + .085;
        var box = target.LogArea;
        if (logFrame == null) logFrame = new Bitmap(box.Width, box.Height, PixelFormat.Format32bppArgb);
        if (target.Automatic)
        {
            if (!CaptureLog(true)) return;
        }
        else
        {
            target.Capture(box, logFrame);
            if (!Visible()) return;
        }
        var current = reader.Mask(logFrame);
        if (SameMask(logMask, current)) return;
        CopySnapshot(current, ref logMask);
        logStarted = now;
        ReadLog(logMask, generation);
    }

    async void ReadLog(byte[] snapshot, int token)
    {
        readingLog = true;
        var area = target.LogArea;
        try
        {
            List<string> lines;
            try { lines = await Task.Run(() => reader.Read(snapshot, area.Width, area.Height)); }
            catch (Exception)
            {
                if (!stopped && token == generation) DisableLog();
                return;
            }
            if (stopped || logDisabled || token != generation || !Ready()) return;
            if (target.Automatic && !CaptureLog(false)) return;
            // Mesmo atrasadas, as linhas passam a fazer parte da referência.
            // Assim não voltam a tocar quando uma linha nova chega.
            double now = clock.Elapsed.TotalSeconds;
            foreach (int id in events.Observe(lines, now, !primeLog && Timely(now - logStarted))) Effect(id);
            primeLog = false;
            SyncMusic();
        }
        catch (Exception)
        {
            if (!stopped && token == generation) onError("Não foi possível conferir a janela ou processar o Server Log.");
        }
        finally { readingLog = false; }
    }

    void Warn(string reason)
    {
        if (Warning != null && Warning.Contains(reason)) return;
        Warning = string.IsNullOrEmpty(Warning) ? reason : Warning + " " + reason;
        if (!paused && !stopped) onPause(false);
    }

    void DisableLog()
    {
        logDisabled = true;
        reader.Clear();
        logMask = null;
        if (logFrame != null) { logFrame.Dispose(); logFrame = null; }
        Warn("Leitura do Server Log indisponível.");
    }

    void DisableSpellOcr()
    {
        supportsOcr = pending = false;
        Warn("Magias restritas aos padrões rápidos.");
    }

    void Tick()
    {
        try
        {
            if (!audio.Fast) { onError(audio.Error); return; }
            if (!Ready()) return;
            double now = clock.Elapsed.TotalSeconds;
            if (scanning && supportsOcr && now - ocrStarted > OcrTimeout) DisableSpellOcr();
            if (readingLog && !logDisabled && now - logStarted > OcrTimeout) DisableLog();
            if (target.Automatic && !Track(now)) return;
            if (target.Area.IsEmpty) { CheckLog(); return; }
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
                // A forma de uma magia não deve bloquear a leitura das outras linhas.
                pending = supportsOcr && (matches == null || matches.Count == 0 ||
                    MoreLines(mask, width, height, matches.Count));
            }
            Trigger();
            if (!pending)
            {
                CheckLog();
                return;
            }
            now = clock.Elapsed.TotalSeconds;
            if (!scanning && now >= nextOcr)
            {
                pending = false;
                ocrStarted = now;
                nextOcr = now + .045;
                CopySnapshot(mask, ref spellSnapshot);
                Recognize(spellSnapshot, session);
            }
            CheckLog();
        }
        catch (Exception)
        {
            onError("A leitura falhou. Confira se a área está visível e se a captura é permitida.");
        }
    }

    // Cada leitor tem uma cópia própria. Só a atualiza depois que o OCR anterior termina.
    internal static void CopySnapshot(byte[] source, ref byte[] snapshot)
    {
        if (snapshot == null || snapshot.Length != source.Length) snapshot = new byte[source.Length];
        Buffer.BlockCopy(source, 0, snapshot, 0, source.Length);
    }

    internal static bool SameMask(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    // Exige ao menos quatro fileiras com cor suficiente e uma separação.
    // Essa busca só acontece quando uma nova máscara já deu um acerto rápido.
    internal static bool MoreLines(byte[] data, int w, int h, int found)
    {
        int bands = 0, rows = 0;
        for (int y = 0; y < h; y++)
        {
            int count = 0;
            for (int i = y * w, end = i + w; i < end && count < 6; i++) count += data[i];
            if (count < 6) rows = 0;
            else if (++rows == 4 && ++bands > found) return true;
        }
        return false;
    }

    internal static void MergeMatches(List<Cue> fast, List<Cue> read)
    {
        foreach (var cue in read)
        {
            // Um prefixo encurtado pelo OCR não deve disparar outra magia.
            if (fast.Exists(hit => hit.Id == cue.Id ||
                hit.Words.StartsWith(cue.Words + " ", StringComparison.OrdinalIgnoreCase) ||
                cue.Words.StartsWith(hit.Words + " ", StringComparison.OrdinalIgnoreCase))) continue;
            fast.Add(cue);
        }
    }

    async void Recognize(byte[] snapshot, int token)
    {
        scanning = true;
        try
        {
            List<Cue> result;
            int w = width, h = height;
            try { result = await Task.Run(async () => catalog.Match(await Sight.OcrOnly(snapshot, w, h))); }
            catch (Exception)
            {
                if (!stopped && token == session) DisableSpellOcr();
                return;
            }
            if (stopped || !supportsOcr || token != session || !Ready() ||
                !Timely(clock.Elapsed.TotalSeconds - ocrStarted) || !SameMask(mask, snapshot)) return;
            if (matches == null || matches.Count == 0) matches = result;
            else MergeMatches(matches, result);
            pending = false;
            Trigger();
        }
        catch (Exception)
        {
            if (!stopped && token == session) onError("Não foi possível conferir a janela ou processar as magias.");
        }
        finally { scanning = false; }
    }

    void Trigger()
    {
        if (matches == null) return;
        double now = clock.Elapsed.TotalSeconds;
        foreach (var cue in matches)
            if (filter.Fresh(cue, now) && !audio.Play(cue)) Effect(cue.Id);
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
