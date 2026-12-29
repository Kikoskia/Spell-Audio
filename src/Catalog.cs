using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

sealed class Cue
{
    public int Id;
    public string Words;
    public string[] Paths;
    public double Cooldown;
}

sealed class Catalog
{
    const string Manifest = "catalog-sound.json";
    const string InvalidFormat = "O catálogo de sons do Tibia está incompleto ou tem um formato incompatível.";
    static readonly Regex DataName = new Regex(@"\Asounds-[a-fA-F0-9]{64}\.dat\z");
    static readonly Regex AudioName = new Regex(@"\Asound-[a-fA-F0-9]{64}\.ogg\z");

    public readonly string Folder;
    public readonly List<Cue> All = new List<Cue>();
    public readonly Dictionary<string, Cue> Words = new Dictionary<string, Cue>(StringComparer.OrdinalIgnoreCase);

    public static string DefaultFolder()
    {
        const string relative = @"Tibia\packages\Tibia\sounds";
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string path = Path.Combine(local, relative);
        string fallback = Path.Combine(profile, @"AppData\Local", relative);
        return HasManifest(path) || !HasManifest(fallback) ? path : fallback;
    }

    public Catalog(string path)
    {
        Folder = ResolveFolder(path);
        var index = ReadIndex();
        using (var stream = typeof(Catalog).Assembly.GetManifestResourceStream("magias.txt"))
        {
            if (stream == null) throw new InvalidDataException("A lista de magias não foi incluída na compilação.");
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] parts = line.Split('|');
                    int id = int.Parse(parts[0], CultureInfo.InvariantCulture);
                    string[] paths;
                    if (!index.TryGetValue(id, out paths)) continue;
                    // O catálogo inclui centenas de efeitos que o aplicativo não usa.
                    // Só consultamos o disco para os arquivos das magias mapeadas.
                    if (paths.Length > 32) throw new InvalidDataException(InvalidFormat);
                    paths = paths.Where(RegularFile).ToArray();
                    if (paths.Length == 0) continue;

                    // O intervalo só evita repetições enquanto o texto continua visível.
                    double seconds = double.Parse(parts[2], CultureInfo.InvariantCulture);
                    var cue = new Cue {
                        Id = id, Words = parts[1], Paths = paths,
                        Cooldown = Math.Max(0.8, Math.Min(3, seconds * 0.78))
                    };
                    Words.Add(cue.Words, cue);
                    All.Add(cue);
                }
            }
        }
        if (All.Count == 0)
            throw new InvalidDataException("Nenhum som de magia disponível. Verifique a instalação do Tibia.");
    }

    static bool IsLocal(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"\A[A-Za-z]:[\\/]")) return false;
        if (path.IndexOf(':', 2) >= 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            path.Contains("*") || path.Contains("?")) return false;
        var drive = new DriveInfo(path.Substring(0, 2));
        return drive.DriveType == DriveType.Fixed || drive.DriveType == DriveType.Removable;
    }

    static bool RegularFile(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0;
    }

    static bool HasManifest(string folder)
    {
        if (!IsLocal(folder)) return false;
        // Verifica de cima para baixo para evitar redirecionamentos para outra pasta ou rede.
        var chain = new Stack<DirectoryInfo>();
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent) chain.Push(dir);
        foreach (var dir in chain)
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return RegularFile(Path.Combine(folder, Manifest));
    }

    static string ResolveFolder(string path)
    {
        if (!IsLocal(path))
            throw new DirectoryNotFoundException("Escolha uma pasta do Tibia em uma unidade local.");
        string root = Path.GetFullPath(path);
        foreach (string suffix in new[] { @"packages\Tibia\sounds", @"Tibia\sounds", "sounds", "" })
        {
            string folder = Path.Combine(root, suffix).TrimEnd('\\', '/');
            if (HasManifest(folder)) return folder;
        }
        throw new DirectoryNotFoundException("Não encontrei o catálogo de sons. Selecione a pasta do Tibia ou a subpasta sounds.");
    }

    byte[] ReadFile(string name, int limit)
    {
        string path = Path.Combine(Folder, name);
        if (!RegularFile(path)) throw new InvalidDataException(InvalidFormat);
        using (var stream = File.OpenRead(path))
        using (var reader = new BinaryReader(stream))
        {
            long length = stream.Length;
            if (length <= 0 || length > limit) throw new InvalidDataException(InvalidFormat);
            var bytes = reader.ReadBytes((int)length);
            if (bytes.Length != length) throw new InvalidDataException(InvalidFormat);
            return bytes;
        }
    }

    string ReadManifest()
    {
        var json = Encoding.UTF8.GetString(ReadFile(Manifest, 65536)).TrimStart('\uFEFF');
        var parser = new JavaScriptSerializer { RecursionLimit = 8, MaxJsonLength = 65536 };
        try
        {
            var rows = parser.DeserializeObject(json) as object[];
            if (rows != null)
                foreach (var item in rows)
                {
                    var row = item as IDictionary<string, object>;
                    object type, name;
                    if (row != null && row.TryGetValue("type", out type) && (type as string) == "sounds" &&
                        row.TryGetValue("file", out name) && name is string && DataName.IsMatch((string)name))
                        return (string)name;
                }
        }
        catch (ArgumentException ex) { throw new InvalidDataException(InvalidFormat, ex); }
        catch (InvalidOperationException ex) { throw new InvalidDataException(InvalidFormat, ex); }
        throw new InvalidDataException(InvalidFormat);
    }

    // No catálogo local, a tabela 1 liga os IDs aos OGG e a tabela 2 liga os eventos aos IDs.
    // As duas podem aparecer em qualquer ordem. Um evento pode ter várias opções de áudio.
    Dictionary<int, string[]> ReadIndex()
    {
        var files = new Dictionary<int, string>();
        var events = new Dictionary<int, int[]>();
        foreach (var record in Fields(ReadFile(ReadManifest(), 4000000)))
        {
            if (record.Tag != 1 && record.Tag != 2) continue;
            var fields = Fields(record.Data).ToList();
            int id = fields.FirstOrDefault(f => f.Tag == 1).Number;
            if (id <= 0) continue;
            if (record.Tag == 1)
            {
                byte[] bytes = fields.FirstOrDefault(f => f.Tag == 2).Data;
                if (bytes == null) continue;
                string name = Encoding.ASCII.GetString(bytes);
                if (AudioName.IsMatch(name)) files[id] = Path.Combine(Folder, name);
            }
            else
            {
                var options = fields.FirstOrDefault(f => f.Tag == 5 || f.Tag == 6);
                if (options.Data != null)
                    events[id] = Fields(options.Data).Where(f => f.Tag == 1).Select(f => f.Number).ToArray();
            }
        }

        var result = new Dictionary<int, string[]>();
        foreach (var pair in events)
        {
            var paths = pair.Value.Where(files.ContainsKey).Select(key => files[key])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length > 0) result.Add(pair.Key, paths);
        }
        return result;
    }

    // Leitor limitado aos tipos de campo usados pelo catálogo Protobuf.
    struct Field
    {
        public int Tag, Number;
        public byte[] Data;
    }

    static int ReadNumber(byte[] bytes, ref int pos)
    {
        int value = 0;
        for (int shift = 0; shift <= 28 && pos < bytes.Length; shift += 7)
        {
            int next = bytes[pos++];
            if (shift == 28 && next > 7) throw new InvalidDataException(InvalidFormat);
            value |= (next & 127) << shift;
            if (next < 128) return value;
        }
        throw new InvalidDataException(InvalidFormat);
    }

    static IEnumerable<Field> Fields(byte[] bytes)
    {
        if (bytes == null) throw new InvalidDataException(InvalidFormat);
        int pos = 0, count = 0;
        while (pos < bytes.Length)
        {
            int key = ReadNumber(bytes, ref pos);
            if (key < 8 || ++count > 16384) throw new InvalidDataException(InvalidFormat);
            var field = new Field { Tag = key >> 3 };
            switch (key & 7)
            {
                case 0:
                    field.Number = ReadNumber(bytes, ref pos);
                    break;
                case 1: pos += 8; break;
                case 2:
                    int size = ReadNumber(bytes, ref pos);
                    if (size > bytes.Length - pos) throw new InvalidDataException(InvalidFormat);
                    field.Data = new byte[size];
                    Buffer.BlockCopy(bytes, pos, field.Data, 0, size);
                    pos += size;
                    break;
                case 5: pos += 4; break;
                default: throw new InvalidDataException(InvalidFormat);
            }
            if (pos > bytes.Length) throw new InvalidDataException(InvalidFormat);
            yield return field;
        }
    }

    static readonly Regex Cast = new Regex(@"^.{1,38}\bcasts\s*:\s*");
    static readonly Regex EndMarks = new Regex(@"[.!,:;\s]+$");
    static readonly Regex Spaces = new Regex(@"\s+");
    static readonly Regex Lux = new Regex(@"\b[i1]ux\b");
    static readonly Regex Exori = new Regex(@"\bex0ri\b");

    public List<Cue> Match(IEnumerable<string> lines)
    {
        var selected = new List<Cue>();
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line) || line.Length > 160) continue;
            Cue cue;
            // O reconhecimento por forma já fornece a frase exata. Só normaliza o resultado do OCR.
            if (!Words.TryGetValue(line, out cue))
            {
                string text = Cast.Replace(line.ToLowerInvariant(), "");
                text = Spaces.Replace(EndMarks.Replace(text, "").Trim(), " ");
                text = Lux.Replace(Exori.Replace(text, "exori"), "lux");
                if (!Words.TryGetValue(text, out cue)) continue;
            }
            if (!selected.Contains(cue)) selected.Add(cue);
        }
        return selected;
    }
}
