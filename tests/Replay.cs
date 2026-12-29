using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

// Mede do instante simulado em que um recorte já está em memória até o
// primeiro bloco com sinal no mixer. Não mede captura, OCR ou saída física.
static class Replay
{
    const int Width = 440, Height = 155, Samples = 100;
    static readonly double Milliseconds = 1000d / Stopwatch.Frequency;

    public static void Run(Catalog book, string folder)
    {
        if (book == null) throw new ArgumentNullException("book");
        if (string.IsNullOrWhiteSpace(folder))
            throw new ArgumentException("Informe a pasta local das capturas.");
        if (Application.MessageLoop)
            throw new InvalidOperationException("Execute o teste fora do loop da interface.");

        var frames = new List<Bitmap>();
        try
        {
            var cues = LoadFrames(book, new DirectoryInfo(folder), frames);
            if (frames.Count == 0)
                throw new InvalidOperationException("Nenhum PNG com uma magia reconhecida pelo método rápido.");
            using (var audio = new SoundBus())
            {
                audio.Warm(book, true).GetAwaiter().GetResult();
                if (!audio.Fast || audio.Cached != audio.Total)
                    throw new InvalidOperationException("Não foi possível preparar todos os efeitos. " + audio.Error);
                audio.Start();
                try { new Trial(book, frames, cues, audio).Measure(); }
                finally { audio.Stop(); }
            }
        }
        finally
        {
            foreach (var frame in frames) frame.Dispose();
        }
    }

    static IEnumerable<FileInfo> Images(DirectoryInfo root)
    {
        if (root.FullName.StartsWith(@"\\"))
            throw new ArgumentException("Use uma pasta local.");
        var drive = new DriveInfo(root.Root.FullName);
        if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
            throw new ArgumentException("A pasta precisa estar em uma unidade local.");
        var path = new Stack<DirectoryInfo>();
        for (var dir = root; dir != null; dir = dir.Parent) path.Push(dir);
        foreach (var dir in path)
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new DirectoryNotFoundException("Selecione uma pasta de capturas existente e sem links.");

        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            foreach (var file in dir.EnumerateFiles("*.png"))
                if ((file.Attributes & FileAttributes.ReparsePoint) == 0) yield return file;
            foreach (var child in dir.EnumerateDirectories())
                if ((child.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(child);
        }
    }

    static List<Cue> LoadFrames(Catalog book, DirectoryInfo folder, List<Bitmap> frames)
    {
        var cues = new List<Cue>();
        foreach (var file in Images(folder).OrderByDescending(f => f.LastWriteTimeUtc))
        {
            using (var image = new Bitmap(file.FullName))
            {
                if (image.Width < Width || image.Height < Height) continue;
                // Mesmo recorte de referência usado na medição anterior.
                int x = Math.Max(0, Math.Min(image.Width - Width, (int)(image.Width * .456) - Width / 2));
                int y = Math.Max(0, Math.Min(image.Height - Height, (int)(image.Height * .455) - Height + 40));
                var area = new Rectangle(x, y, Width, Height);
                int count;
                var mask = Sight.Filter(image, area, out count);
                if (count < 45) continue;
                var found = book.Match(Sight.FindShapes(mask, Width, Height));
                if (found.Count != 1 || cues.Contains(found[0])) continue;
                frames.Add(image.Clone(area, PixelFormat.Format32bppArgb));
                cues.Add(found[0]);
                if (cues.Count == 8) break;
            }
        }
        return cues;
    }

    sealed class Trial
    {
        readonly Catalog book;
        readonly List<Bitmap> frames;
        readonly List<Cue> cues;
        readonly SoundBus audio;
        readonly Random random = new Random(814);
        readonly byte[] pixels = new byte[Width * Height * 4], mask = new byte[Width * Height];
        readonly List<double> wait = new List<double>(), vision = new List<double>();
        readonly List<double> submit = new List<double>(), mixer = new List<double>(), total = new List<double>();
        Pulse pulse;
        Exception failure;
        bool busy;
        int processed;
        long due;

        public Trial(Catalog book, List<Bitmap> frames, List<Cue> cues, SoundBus audio)
        {
            this.book = book;
            this.frames = frames;
            this.cues = cues;
            this.audio = audio;
        }

        public void Measure()
        {
            // Pulse precisa do contexto de sincronização instalado pelo Windows Forms.
            Application.Idle += Begin;
            try { Application.Run(); }
            finally
            {
                Application.Idle -= Begin;
                if (pulse != null) pulse.Dispose();
            }
            if (failure != null) throw new InvalidOperationException("Falha no teste. " + failure.Message, failure);
            if (total.Count != Samples) throw new InvalidOperationException("Medição interrompida.");
            Print("Espera até a leitura", wait);
            Print("Filtro e reconhecimento", vision);
            Print("Envio ao mixer", submit);
            Print("Do reconhecimento ao bloco com sinal", mixer);
            Print("Do recorte em memória ao bloco com sinal", total);
        }

        void Begin(object sender, EventArgs args)
        {
            Application.Idle -= Begin;
            try
            {
                int interval = CastMonitor.PollInterval(frames[0].Size);
                Console.WriteLine("{0} magias, {1} amostras, intervalo de {2} ms. Saída silenciada.",
                    frames.Count, Samples, interval);
                pulse = new Pulse(Tick);
                due = Stopwatch.GetTimestamp() + (long)(32 / Milliseconds);
                pulse.Interval = interval;
            }
            catch (Exception error) { Finish(error); }
        }

        async void Tick()
        {
            long now = Stopwatch.GetTimestamp();
            if (busy || now < due) return;
            busy = true;
            try
            {
                int index = processed % frames.Count;
                int count;
                Sight.Filter(frames[index], new Rectangle(0, 0, Width, Height), out count, pixels, mask);
                var found = book.Match(Sight.FindShapes(mask, Width, Height));
                if (count < 45 || found.Count != 1 || found[0].Id != cues[index].Id)
                    throw new InvalidOperationException("A magia reconhecida mudou durante o teste.");
                long recognized = Stopwatch.GetTimestamp();
                // Mesmo caminho usado pelo monitor logo ao iniciar. O teste de
                // áudio separado percorre todas as variantes após a pré-carga.
                if (!audio.Play(found[0]))
                    throw new InvalidOperationException("O mixer recusou o efeito. " + audio.Error);
                long sent = Stopwatch.GetTimestamp();
                long signal;
                while ((signal = audio.SignalTick) == 0)
                {
                    if (!audio.Fast || (Stopwatch.GetTimestamp() - now) * Milliseconds >= 500)
                        throw new TimeoutException("Nenhum bloco com sinal em 500 ms. " + audio.Error);
                    await Task.Delay(1);
                }
                if (signal < recognized) throw new InvalidOperationException("Sinal de uma reprodução anterior.");
                audio.Clear();
                // A primeira reprodução aquece o código e não entra nos percentis.
                if (processed++ > 0)
                {
                    wait.Add((now - due) * Milliseconds);
                    vision.Add((recognized - now) * Milliseconds);
                    submit.Add((sent - recognized) * Milliseconds);
                    mixer.Add((signal - recognized) * Milliseconds);
                    total.Add((signal - due) * Milliseconds);
                }
                if (total.Count == Samples) { Finish(null); return; }
                due = Stopwatch.GetTimestamp() + (long)((25 + random.NextDouble() * 32) / Milliseconds);
            }
            catch (Exception error) { Finish(error); }
            finally { busy = false; }
        }

        void Finish(Exception error)
        {
            failure = error;
            if (pulse != null) pulse.Stop();
            Application.ExitThread();
        }

        static void Print(string label, List<double> data)
        {
            data.Sort();
            Console.WriteLine("{0} (ms)  mediana {1:F4}  p95 {2:F4}  máximo {3:F4}",
                label, data[data.Count / 2], data[(int)(data.Count * .95)], data[data.Count - 1]);
        }
    }
}
