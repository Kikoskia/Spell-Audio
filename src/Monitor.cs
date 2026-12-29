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
    readonly Action<bool> onPause;
    readonly Action<string> onError;
    Bitmap frame;
    byte[] pixels, mask, previous;
    List<Cue> matches;
    bool stopped, paused, scanning, pending;
    double nextOcr, ocrStarted;
    int session;

    public static int PollInterval(Size size) { return size.Width * size.Height <= 90000 ? 4 : 8; }

    public CastMonitor(Target target, Catalog catalog, SoundBus audio, bool supportsOcr,
        Action<bool> onPause, Action<string> onError)
    {
        this.target = target;
        this.catalog = catalog;
        this.audio = audio;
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
        session++;
        if (frame != null) frame.Dispose();
        frame = null;
        mask = pixels = previous = null;
        matches = null;
        pending = false;
        nextOcr = 0;
        audio.Clear();
    }

    bool Ready()
    {
        if (stopped) return false;
        switch (target.Check())
        {
            case Target.State.Changed:
                onError("A janela mudou de lugar, de tamanho ou foi fechada. Marque a área de novo.");
                return false;
            case Target.State.Hidden:
                if (!paused)
                {
                    paused = true;
                    timer.Interval = 100;
                    Release();
                    onPause(true);
                }
                return false;
            default:
                if (paused)
                {
                    paused = false;
                    timer.Interval = PollInterval(target.Area.Size);
                    onPause(false);
                }
                return true;
        }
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
            target.Capture(frame);
            if (!Ready()) return;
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
            if (filter.Fresh(cue, now)) audio.Play(cue);
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        timer.Dispose();
        Release();
    }
}
