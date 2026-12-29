using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

sealed partial class Events
{
    const int NoTrackChange = -2;
    static readonly Regex CreatureLabel = new Regex(@"^[a-z][a-z '–-]{1,63}$");
    static readonly Regex Greeting = new Regex(@"^(?:congratulations|parabéns)[!,:. ]+");
    static readonly Regex Progress = new Regex(
        @"^(?:you (?:advanced (?:from|to|in)|have advanced|gained a level|(?:have )?(?:earned|unlocked) (?:an? |the )?(?:new )?achievement)" +
        @"|(?:new )?achievement (?:unlocked|earned|completed)|level up|you reached level [0-9]+" +
        @"|você (?:avançou (?:de|para|em)|subiu de nível|desbloqueou (?:uma |a )?conquista)|conquista desbloqueada)\b");
    static readonly Regex Bestiary = new Regex(
        @"^(?:(?:your |the |seu |o seu )?(?:bestiary|bestiário|bosstiary|quest ?log)(?: entry)? (?:has been |was |foi )?" +
        @"(?:updated|unlocked|completed|atualizado|concluído|desbloqueado)" +
        @"|(?:a |an )?(?:new )?(?:bestiary|bosstiary|quest ?log) entry (?:has been |was )?(?:added|updated|unlocked|completed)" +
        @"|(?:you (?:have )?(?:unlocked|completed|added|discovered|finished|made progress)|(?:a |an )?new (?:creature|entry)|an entry)" +
        @" [^:]{0,90}\b(?:bestiary|bosstiary|quest ?log)|(?:nova entrada|você (?:completou|desbloqueou|concluiu)) [^:]{0,90}\bbestiário" +
        @"|(?:new )?(?:quest|task) (?:completed|updated)|you (?:have )?completed (?:the |a )?(?:quest|task))\b");
    static readonly Regex Region = new Regex(
        @"^(?:you (?:have )?(?:entered|arrived (?:at|in))|you are now in|welcome to) (?:the |an? )?(.{2,40})$");
    static readonly Regex Water = new Regex(@"^you (?:dive|are diving|swim) (?:deep )?underwater\b");
    static readonly Regex Attacker = new Regex(@"\b(?:attack by|attack of|caused by) (?:an? |the )?([a-z '–-]{2,48})$");
    static readonly Regex SelfAttack = new Regex(
        @"^(?:you attack (?:an? |the )?[a-z][a-z '–-]{1,42}$|you hit [a-z '–-]{2,42} for " + Amount +
        @" (?:physical damage|hitpoints?)$|you deal " + Amount + @" (?:points? of )?physical damage to " +
        @"[a-z '–-]+$|[a-z '–-]+ loses " + Amount + @" hitpoints? due to your (?:melee |distance |physical )?attack$)");

    readonly HashSet<int> notices = new HashSet<int>();
    readonly HashSet<int> nextNotices = new HashSet<int>();
    bool noticesPrimed;
    Catalog book;
    Discovery discoveries;
    int musicIndex = -1;
    public int MusicIndex { get { return musicIndex; } private set { musicIndex = value; } }
    public int WeaponId { get; set; }
    public bool HistoryUnavailable { get { return discoveries != null && discoveries.Unavailable; } }

    // Uma sessão corresponde a um único personagem. Pausar não apaga as preferências.
    public void Configure(Catalog catalog, string character, bool remember)
    {
        Configure(catalog, remember && !string.IsNullOrWhiteSpace(character)
            ? new Discovery(character, Discovery.Local) : null);
    }

    internal void Configure(Catalog catalog, Discovery discovery)
    {
        book = catalog;
        MusicIndex = -1;
        discoveries = discovery;
        Reset();
    }

    // O horário do log e o ID do efeito já identificam os sons comuns.
    // Uma regra só de música também precisa de uma chave para não reiniciar a faixa.
    static int EventKey(int effect, int track)
    {
        return track == NoTrackChange ? effect : int.MaxValue - 1 - track;
    }

    static int Notification(string text)
    {
        if (text.StartsWith("congratulations", StringComparison.Ordinal) || text.StartsWith("parabéns", StringComparison.Ordinal))
            text = Greeting.Replace(text, "");
        if (Progress.IsMatch(text)) return 2772;
        if (Bestiary.IsMatch(text)) return 2771;
        return 0;
    }

    // Categorias de ambiente do catálogo. Só se aplica a textos explícitos de entrada.
    // A música de uma região depende das regras escolhidas pelo usuário.
    int EnvironmentSound(string text)
    {
        if (book == null) return 0;
        int id;
        if (Water.IsMatch(text)) id = 32;
        else
        {
            var match = Region.Match(text);
            if (!match.Success) return 0;
            switch (match.Groups[1].Value)
            {
                case "city": case "town": case "thais": case "venore": case "carlin":
                case "edron": case "ab'dendriel": case "darashia": case "ankrahmun":
                case "port hope": case "liberty bay": case "yalahar": case "svargrond":
                case "kazordoon": case "rathleton": case "issavi": case "depot": id = 11; break;
                case "harbour": case "harbor": case "port": case "docks": id = 14; break;
                case "cavern": case "cave": case "caves": case "mine": id = 15; break;
                case "swamp": case "marsh": id = 23; break;
                case "underwater area": case "underwater world": id = 32; break;
                case "sea": case "ocean": case "beach": id = 82; break;
                default: return 0;
            }
        }
        int clip;
        return book.Ambients.TryGetValue(id, out clip) ? -clip : 0;
    }

    int Resolve(string message, bool banner, out int track, out int key)
    {
        if (!tracks.TryGetValue(message, out track)) track = NoTrackChange;
        int effect;
        if (custom.TryGetValue(message, out effect))
        {
            key = EventKey(effect, track);
            return effect;
        }
        effect = banner ? Notification(message) : Identify(message);
        if (effect == 0) effect = EnvironmentSound(message);
        // Uma mudança na lista de batalha ou no equipamento não cria outro ataque
        // para a mesma linha. A chave vem da mensagem antes das estimativas.
        key = EventKey(effect, track);
        if (effect == 2008 && message.StartsWith("you lose ", StringComparison.Ordinal))
        {
            var source = Attacker.Match(message);
            int attack = source.Success ? MonsterAttack(CreatureSound(source.Groups[1].Value)) : battleAttack;
            if (attack != 0) return attack;
        }
        // Uma arma visível não identifica o autor de dano elemental ou recebido.
        int weapon = WeaponId;
        if (!banner && (effect == 0 || effect == 2008) &&
            message.IndexOf(" with ", StringComparison.Ordinal) < 0 && SelfAttack.IsMatch(message))
        {
            key = EventKey(2008, track);
            if (weapon == 1 || (weapon >= 3 && weapon <= 9) || (weapon >= 13 && weapon <= 19)) return weapon;
        }
        return effect;
    }

    // O primeiro quadro e leituras atrasadas servem apenas de referência.
    // Um aviso pode ocupar duas linhas e também aparecer no Server Log.
    public List<int> Notices(IEnumerable<string> lines, double time, bool emit = true)
    {
        var result = new List<int>();
        nextNotices.Clear();
        string previous = null;
        foreach (string raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 240) { previous = null; continue; }
            string text = Normalize(raw);
            int track, key;
            int effect = Resolve(text, true, out track, out key);
            if (effect == 0 && track == NoTrackChange && previous != null && previous.Length + text.Length < 240)
                effect = Resolve(previous + " " + text, true, out track, out key);
            previous = text;
            if (key == 0) continue;
            if (!nextNotices.Add(key) || notices.Contains(key) || !noticesPrimed || !emit) continue;
            if (track != NoTrackChange) MusicIndex = track;
            if (effect != 0 && result.Count < 4 && Fresh(effect, time)) result.Add(effect);
        }
        notices.Clear();
        notices.UnionWith(nextNotices);
        noticesPrimed = true;
        return result;
    }
}

// Guarda apenas identificadores opacos de pares personagem/criatura. Um saque visto
// pelo app não confirma abate, primeiro encontro real ou avanço no Bestiário.
sealed class Discovery
{
    static readonly Lazy<Ledger> Store = new Lazy<Ledger>(() => new Ledger(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpellAudio")));
    internal static Ledger Local { get { return Store.Value; } }

    readonly string profile;
    readonly Ledger ledger;
    internal bool Unavailable { get { return ledger.Unavailable; } }

    internal Discovery(string character, Ledger ledger)
    {
        this.ledger = ledger;
        profile = Token(character.Trim().ToUpperInvariant()).ToString("N");
    }

    static Guid Token(string key)
    {
        using (var hash = SHA256.Create())
        {
            byte[] digest = hash.ComputeHash(Encoding.UTF8.GetBytes(key));
            var bytes = new byte[16];
            Buffer.BlockCopy(digest, 0, bytes, 0, bytes.Length);
            return new Guid(bytes);
        }
    }

    internal bool First(string creature)
    {
        if (Events.CreatureSound(creature) == 0) return false;
        return ledger.Add(Token(profile + ":" + creature.Trim().ToUpperInvariant()));
    }

    internal sealed class Ledger
    {
        const int Limit = 4096;
        readonly object sync = new object();
        readonly HashSet<Guid> seen = new HashSet<Guid>();
        readonly Queue<Guid> order = new Queue<Guid>();
        readonly string folder, path;
        bool dirty;
        Task pending;
        internal volatile bool Unavailable;

        internal Ledger(string directory)
        {
            folder = directory;
            path = Path.Combine(folder, "historico-v1.dat");
            try
            {
                Validate();
                if (!File.Exists(path)) return;
                using (var stream = File.OpenRead(path))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length > Limit * 16 || stream.Length % 16 != 0) throw new InvalidDataException();
                    while (stream.Position < stream.Length)
                    {
                        var id = new Guid(reader.ReadBytes(16));
                        if (seen.Add(id)) order.Enqueue(id);
                    }
                }
            }
            catch (IOException) { Unavailable = true; }
            catch (InvalidDataException) { Unavailable = true; }
            catch (UnauthorizedAccessException) { Unavailable = true; }
        }

        void Validate()
        {
            if (!Path.IsPathRooted(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal))
                throw new InvalidDataException();
            var drive = new DriveInfo(Path.GetPathRoot(folder));
            if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
                throw new InvalidDataException();
            var stack = new Stack<DirectoryInfo>();
            for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent) stack.Push(dir);
            foreach (var dir in stack)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException();
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException();
        }

        internal bool Add(Guid id)
        {
            lock (sync)
            {
                if (!seen.Add(id)) return false;
                order.Enqueue(id);
                if (order.Count > Limit) seen.Remove(order.Dequeue());
                if (!Unavailable)
                {
                    dirty = true;
                    if (pending == null) pending = Task.Run((Action)Save);
                }
                return true;
            }
        }

        internal Task Pending { get { lock (sync) return pending ?? Task.FromResult(0); } }

        // Agrupa mudanças no mesmo lote, sem manter o bloqueio durante a escrita.
        void Save()
        {
            try
            {
                while (true)
                {
                    Guid[] snapshot;
                    lock (sync)
                    {
                        if (!dirty) { pending = null; return; }
                        snapshot = order.ToArray();
                        dirty = false;
                    }
                    Validate();
                    Directory.CreateDirectory(folder);
                    string temporary = Path.Combine(folder, Path.GetRandomFileName());
                    bool created = false;
                    try
                    {
                        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            created = true;
                            foreach (var id in snapshot)
                            {
                                var bytes = id.ToByteArray();
                                file.Write(bytes, 0, bytes.Length);
                            }
                        }
                        if (File.Exists(path)) File.Replace(temporary, path, null);
                        else File.Move(temporary, path);
                        created = false;
                    }
                    finally { if (created) File.Delete(temporary); }
                }
            }
            catch (IOException) { Unavailable = true; }
            catch (InvalidDataException) { Unavailable = true; }
            catch (UnauthorizedAccessException) { Unavailable = true; }
        }
    }
}
