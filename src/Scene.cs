using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// Duas observações iguais antes de ativar uma referência. Um conflito a desarma.
sealed class StableHint
{
    int prior;
    public int Value { get; private set; }

    public int Update(int value)
    {
        Value = value == prior ? value : 0;
        prior = value;
        return Value;
    }

    public void Reset() { prior = Value = 0; }
}

sealed class Impacts
{
    readonly Dictionary<int, double> inferred = new Dictionary<int, double>();
    readonly Dictionary<int, double> confirmed = new Dictionary<int, double>();

    public void Clear() { inferred.Clear(); confirmed.Clear(); }

    public bool Allow(int id, bool visual, double now)
    {
        if (id < 2002 || id > 2012) return true;
        double other;
        var source = visual ? inferred : confirmed;
        var opposite = visual ? confirmed : inferred;
        if (opposite.TryGetValue(id, out other) && now - other < .32) return false;
        source[id] = now;
        return true;
    }
}

static class Pixels
{
    public static void Copy(Bitmap image, ref int[] pixels)
    {
        int w = image.Width, h = image.Height;
        if (pixels == null || pixels.Length != w * h) pixels = new int[w * h];
        var bits = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            if (bits.Stride == w * 4) Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
            else for (int i = 0; i < h; i++)
                Marshal.Copy(IntPtr.Add(bits.Scan0, i * bits.Stride), pixels, i * w, w);
        }
        finally { image.UnlockBits(bits); }
    }
}

// Procura surtos locais de cor com núcleo brilhante num cenário estável.
// Esses indícios visuais não identificam lançador, alvo nem dano confirmado.
sealed class Animation
{
    public struct Hit { public int Id; public float Pan; }
    const int Cell = 32;
    int[] current, previous;
    int width, height;
    readonly double[] until = new double[3];
    readonly List<Hit> hits = new List<Hit>(3);
    double last;

    public static Rectangle Crop(Rectangle view)
    {
        int w = Math.Min(view.Width, 640), h = Math.Min(view.Height, 448);
        return new Rectangle(view.X + (view.Width - w) / 2, view.Y + (view.Height - h) / 2, w, h);
    }

    public void Clear()
    {
        previous = current = null;
        Array.Clear(until, 0, until.Length);
        last = 0;
    }

    static bool Changed(int a, int b)
    {
        return Math.Abs((a & 255) - (b & 255)) + Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) +
            Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)) > 110;
    }

    public List<Hit> Scan(Bitmap image, double now)
    {
        hits.Clear();
        Pixels.Copy(image, ref current);
        if (previous != null && width == image.Width && height == image.Height && now - last <= .22)
        {
            int different = 0, total = 0;
            for (int y = 1; y < height; y += 6)
                for (int i = y * width + 1, end = (y + 1) * width; i < end; i += 6)
                {
                    if (Changed(current[i], previous[i])) different++;
                    total++;
                }
            if (different >= 3 && different * 6 < total)
                for (int y = 0; y <= height - Cell; y += Cell / 2)
                    for (int x = 0; x <= width - Cell; x += Cell / 2)
                        Check(x, y, now);
        }
        width = image.Width;
        height = image.Height;
        var swap = previous;
        previous = current;
        current = swap;
        last = now;
        return hits;
    }

    void Check(int x, int y, double now)
    {
        int fire = 0, ice = 0, energy = 0, white = 0, gold = 0, rows = 0;
        for (int row = y; row < y + Cell; row += 2)
        {
            int count = 0;
            for (int i = row * width + x, end = i + Cell; i < end; i += 2)
            {
                int p = current[i], r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
                if ((r < 220 && b < 220) || !Changed(p, previous[i])) continue;
                if (r > 226 && g > 226 && b > 226) white++;
                else if (r > 238 && g >= 205 && b < 100) gold++;
                else if (r > 232 && g > 65 && g < 180 && b < 64) fire++;
                else if (b > 228 && g > 185 && r < 112) ice++;
                else if (b > 229 && g < 115 && r >= 126 && r < 223) energy++;
                else continue;
                count++;
            }
            if (count >= 3) rows++;
        }
        if (rows < 9) return;
        int index = fire >= 40 && gold >= 14 ? 0 : energy >= 42 && white >= 12 ? 1 :
            ice >= 42 && white >= 12 ? 2 : -1;
        if (index < 0 || until[index] > now) return;
        until[index] = now + .48;
        hits.Add(new Hit { Id = index == 0 ? 2002 : index == 1 ? 2003 : 2005,
            Pan = ((x + Cell / 2f) / width - .5f) * 1.4f });
    }
}

// Referências opcionais fornecidas pelo jogador, sempre na escala da tela.
// Uma referência é um recorte pequeno, nunca uma captura salva pelo programa.
sealed class References
{
    sealed class Sample
    {
        public int Id, Width, Height, Anchor;
        public int[] Colors;
    }

    readonly List<Sample> weapons = new List<Sample>(), regions = new List<Sample>();
    static readonly Regex Pattern = new Regex(@"^(arma|musica)-([0-9]{1,6})(?:-[0-9]{1,3})?\.png$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public bool HasWeapons { get { return weapons.Count != 0; } }
    public bool HasRegions { get { return regions.Count != 0; } }

    public void Load(Catalog book)
    {
        Load(book, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SpellAudio", "referencias"));
    }

    static int Dimension(byte[] header, int start)
    {
        if (header[start] != 0 || header[start + 1] != 0) return 0;
        return header[start + 2] * 256 + header[start + 3];
    }

    internal void Load(Catalog book, string folder)
    {
        var dir = new DirectoryInfo(folder);
        if (!dir.Exists) return;
        const string problem = "Confira os recortes em referencias. Use até 24 PNGs opacos de 16 a 96 px, com IDs válidos.";
        if (dir.Parent == null || dir.FullName.StartsWith(@"\\", StringComparison.Ordinal)) throw new InvalidDataException(problem);
        var drive = new DriveInfo(dir.Root.FullName);
        if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) throw new InvalidDataException(problem);
        for (var parent = dir; parent != null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException(problem);
        foreach (var file in dir.EnumerateFiles("*.png"))
        {
            var name = Pattern.Match(file.Name);
            if (!name.Success) continue;
            int id = int.Parse(name.Groups[2].Value), index;
            bool item = name.Groups[1].Value.Equals("arma", StringComparison.OrdinalIgnoreCase);
            if (item)
            {
                if (!(id == 1 || (id >= 3 && id <= 9) || (id >= 13 && id <= 19)) ||
                    !book.Effects.ContainsKey(id)) throw new InvalidDataException(problem);
            }
            else if (book.TryTrack(id, out index)) id = index + 1;
            else throw new InvalidDataException(problem);
            if (weapons.Count + regions.Count >= 24 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException(problem);
            using (var input = file.OpenRead())
            {
                byte[] header = new byte[24];
                if (input.Length > 131072 || input.Read(header, 0, 24) != 24 ||
                    BitConverter.ToUInt64(header, 0) != 0x0a1a0a0d474e5089UL ||
                    BitConverter.ToUInt32(header, 8) != 0x0d000000U ||
                    BitConverter.ToUInt32(header, 12) != 0x52444849U) throw new InvalidDataException(problem);
                int w = Dimension(header, 16), h = Dimension(header, 20);
                if (w < 16 || w > 96 || h < 16 || h > 96) throw new InvalidDataException(problem);
                input.Position = 0;
                using (var image = new Bitmap(input))
                {
                    if (image.Width != w || image.Height != h) throw new InvalidDataException(problem);
                    var sample = new Sample { Id = id, Width = w, Height = h };
                    Pixels.Copy(image, ref sample.Colors);
                    var colors = new Dictionary<int, int>();
                    for (int i = 0; i < sample.Colors.Length; i++)
                    {
                        int color = sample.Colors[i], count;
                        if ((color >> 24) != -1) throw new InvalidDataException(problem);
                        sample.Colors[i] = color & 0xffffff;
                        colors.TryGetValue(color & 0xf8f8f8, out count);
                        colors[color & 0xf8f8f8] = count + 1;
                    }
                    if (colors.Count < 5) throw new InvalidDataException(problem);
                    for (int i = 1; i < sample.Colors.Length; i++)
                        if (colors[sample.Colors[i] & 0xf8f8f8] < colors[sample.Colors[sample.Anchor] & 0xf8f8f8])
                            sample.Anchor = i;
                    (item ? weapons : regions).Add(sample);
                }
            }
        }
    }

    static bool Contains(int[] frame, int w, int h, Sample sample)
    {
        int sw = sample.Width, sh = sample.Height, mid = (sh / 2) * sw + sw / 2;
        int[] pattern = sample.Colors;
        int anchor = (sample.Anchor / sw) * w + sample.Anchor % sw;
        for (int y = 0; y <= h - sh; y++)
            for (int pos = y * w, end = pos + w - sw; pos <= end; pos++)
            {
                if (frame[pos + anchor] != pattern[sample.Anchor] ||
                    frame[pos] != pattern[0] || frame[pos + sw - 1] != pattern[sw - 1] ||
                    frame[pos + (sh / 2) * w + sw / 2] != pattern[mid]) continue;
                int i = 0;
                while (i < pattern.Length && frame[pos + (i / sw) * w + (i % sw)] == pattern[i]) i++;
                if (i == pattern.Length) return true;
            }
        return false;
    }

    public int Match(Bitmap image, bool item)
    {
        int[] frame = null;
        Pixels.Copy(image, ref frame);
        // GDI pode devolver pixels RGB com o canal alfa zerado.
        for (int i = 0; i < frame.Length; i++) frame[i] &= 0xffffff;
        int result = 0;
        foreach (var sample in item ? weapons : regions)
        {
            if (sample.Id == result || !Contains(frame, image.Width, image.Height, sample)) continue;
            if (result != 0) return 0;
            result = sample.Id;
        }
        return result;
    }

    public static bool Water(Bitmap image)
    {
        int[] frame = null;
        Pixels.Copy(image, ref frame);
        int water = 0, total = 0;
        for (int y = image.Height / 6; y < image.Height * 5 / 6; y += 3)
            for (int x = image.Width / 6; x < image.Width * 5 / 6; x += 3)
            {
                int p = frame[image.Width * y + x];
                int b = p & 255, g = (p >> 8) & 255, r = (p >> 16) & 255;
                if (b > 145 && b > g + 75 && b > r + 95) water++;
                total++;
            }
        return total > 0 && water * 100 >= total * 64 && water * 100 <= total * 99;
    }
}
