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
    const RegexOptions FileOptions = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    static readonly Regex DataName = new Regex(@"\Asounds-[a-f0-9]{64}\.dat\z", FileOptions);
    static readonly Regex AudioName = new Regex(@"\Asound-[a-f0-9]{64}\.ogg\z", FileOptions);

    public readonly string Folder;
    public readonly string[] Music;
    readonly List<int> trackIds = new List<int>();
    readonly Dictionary<int, int> trackIndexes = new Dictionary<int, int>();
    public readonly Dictionary<int, int> Ambients = new Dictionary<int, int>();
    // Os IDs do catálogo não são contíguos. O índice depende das faixas instaladas.
    internal int TrackId(int index) { return trackIds[index]; }
    internal bool TryTrack(int id, out int index) { return trackIndexes.TryGetValue(id, out index); }

    // LocalClips usa o ID do arquivo. Effects usa o ID do evento, que pode ter várias versões.
    public readonly Dictionary<int, string> LocalClips = new Dictionary<int, string>();
    public readonly Dictionary<int, Cue> Effects = new Dictionary<int, Cue>();
    // All e Words contêm só as magias reconhecíveis por texto.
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
        try
        {
            Folder = ResolveFolder(path);
            Music = ReadIndex();
        }
        catch (PathTooLongException ex)
        {
            throw new InvalidDataException("O caminho dos sons é longo demais. Use uma instalação mais próxima da raiz da unidade.", ex);
        }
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
                    Cue cue;
                    if (!Effects.TryGetValue(id, out cue)) continue;

                    // O intervalo só evita repetições enquanto o texto continua visível.
                    double seconds = double.Parse(parts[2], CultureInfo.InvariantCulture);
                    cue.Words = parts[1];
                    cue.Cooldown = Math.Max(0.8, Math.Min(3, seconds * 0.78));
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
        // A preferência salva já aponta para a pasta de sons.
        foreach (string suffix in new[] { "", @"packages\Tibia\sounds", @"Tibia\sounds", "sounds" })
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
                        row.TryGetValue("file", out name) && name is string && DataName.IsMatch((string)name) &&
                        RegularFile(Path.Combine(Folder, (string)name)))
                        return (string)name;
                }
        }
        catch (ArgumentException ex) { throw new InvalidDataException(InvalidFormat, ex); }
        catch (InvalidOperationException ex) { throw new InvalidDataException(InvalidFormat, ex); }
        throw new InvalidDataException(InvalidFormat);
    }

    // Arquivos (1), eventos (2), ambientes (3), itens (4) e músicas (5) podem vir em qualquer ordem.
    // O ID de uma faixa não é o ID do arquivo. Essa leitura só indexa os caminhos locais.
    string[] ReadIndex()
    {
        var raw = ReadFile(ReadManifest(), 4000000);
        // Uma única consulta à pasta evita abrir cada arquivo para validar os atributos.
        var local = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int examined = 0;
        foreach (var file in new DirectoryInfo(Folder).EnumerateFiles("sound-*.ogg"))
        {
            if (++examined > 16384) throw new InvalidDataException(InvalidFormat);
            if ((file.Attributes & FileAttributes.ReparsePoint) == 0 && AudioName.IsMatch(file.Name))
                local[file.Name] = file.FullName;
        }
        var files = new Dictionary<int, string>();
        var events = new Dictionary<int, int[]>();
        var clips = new HashSet<int>();
        var tracks = new SortedDictionary<int, int>();
        var beds = new Dictionary<int, int>();
        foreach (var record in Fields(raw))
        {
            if (record.Tag < 1 || record.Tag > 5) continue;
            var fields = Fields(record.Data).ToList();
            int id = fields.FirstOrDefault(f => f.Tag == 1).Number;
            if (id <= 0) continue;
            if (record.Tag == 1)
            {
                byte[] bytes = fields.FirstOrDefault(f => f.Tag == 2).Data;
                if (bytes == null) continue;
                string name = Encoding.ASCII.GetString(bytes);
                string path;
                if (!local.TryGetValue(name, out path)) continue;
                if (files.ContainsKey(id)) throw new InvalidDataException(InvalidFormat);
                files.Add(id, path);
            }
            else if (record.Tag == 3)
            {
                // O campo 2 é o som de fundo. Os demais sons do ambiente já são eventos.
                int bed = fields.FirstOrDefault(f => f.Tag == 2).Number;
                clips.Add(bed);
                beds[id] = bed;
            }
            else if (record.Tag == 4)
            {
                // Os IDs de itens não são arquivos. Cada opção traz a referência de áudio.
                foreach (var option in fields.Where(f => f.Tag == 3 && f.Data != null))
                    clips.Add(Fields(option.Data).FirstOrDefault(f => f.Tag == 2).Number);
            }
            else if (record.Tag == 5)
            {
                int fileId = fields.FirstOrDefault(f => f.Tag == 2).Number;
                if (tracks.ContainsKey(id)) throw new InvalidDataException(InvalidFormat);
                if (fileId > 0) tracks.Add(id, fileId);
            }
            else
            {
                var options = fields.FirstOrDefault(f => f.Tag == 5 || f.Tag == 6);
                if (options.Data != null)
                {
                    if (events.ContainsKey(id)) throw new InvalidDataException(InvalidFormat);
                    var variants = VariantIds(options.Data).Where(n => n > 0).Distinct().Take(33).ToArray();
                    if (variants.Length > 32) throw new InvalidDataException(InvalidFormat);
                    events.Add(id, variants);
                    clips.UnionWith(variants);
                }
            }
        }

        // Uma música nunca entra no mixer de efeitos, mesmo com uma referência cruzada.
        var music = new List<string>();
        var songs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in tracks)
        {
            string path;
            if (!files.TryGetValue(track.Value, out path)) continue;
            int index;
            if (!songs.TryGetValue(path, out index))
            {
                index = music.Count;
                music.Add(path);
                songs.Add(path, index);
                trackIds.Add(track.Key);
            }
            trackIndexes.Add(track.Key, index);
        }
        foreach (int id in clips)
        {
            string path;
            if (files.TryGetValue(id, out path) && !songs.ContainsKey(path)) LocalClips.Add(id, path);
        }
        foreach (var bed in beds)
            if (LocalClips.ContainsKey(bed.Value)) Ambients.Add(bed.Key, bed.Value);
        foreach (var pair in events)
        {
            var paths = pair.Value.Where(LocalClips.ContainsKey).Select(key => LocalClips[key])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length == 0) continue;
            Effects.Add(pair.Key, new Cue { Id = pair.Key, Words = "", Paths = paths });
        }
        return music.ToArray();
    }

    // Protobuf permite tanto um campo por ID quanto uma sequência compactada de IDs.
    static IEnumerable<int> VariantIds(byte[] bytes)
    {
        foreach (var option in Fields(bytes))
        {
            if (option.Tag != 1) continue;
            if (option.Data == null)
            {
                yield return option.Number;
                continue;
            }
            int pos = 0;
            while (pos < option.Data.Length) yield return ReadNumber(option.Data, ref pos);
        }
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

    static readonly Regex Cast = new Regex(@"^[\p{L}\p{M}0-9'’ -]{1,38}\bcasts\s*:\s*");
    static readonly char[] EndMarks = { ' ', '.', '!', ',', ':', ';' };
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
                string text = Cast.Replace(line.Trim().ToLowerInvariant(), "");
                text = Spaces.Replace(text, " ").TrimEnd(EndMarks);
                text = Lux.Replace(Exori.Replace(text, "exori"), "lux");
                if (!Words.TryGetValue(text, out cue)) continue;
            }
            if (!selected.Contains(cue)) selected.Add(cue);
        }
        return selected;
    }
}
