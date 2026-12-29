using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Dois quadros válidos, separados no tempo, antes de autorizar qualquer saída.
// Uma única perda da janela ou das barras desarma o áudio.
sealed class GameGate
{
    double first = -1;
    public bool Active { get; private set; }

    public bool Observe(bool valid, double time)
    {
        if (!valid) { first = -1; Active = false; }
        else if (first < 0) first = time;
        else if (time - first >= .12) Active = true;
        return Active;
    }
}

sealed partial class Events
{
    static readonly Regex Stamp = new Regex(@"^([01]?[0-9]|2[0-3]):([0-5][0-9])(?::([0-5][0-9]))? ");
    static readonly Regex Space = new Regex(@"\s+");
    const string Amount = @"[1-9][0-9]*(?:[,.][0-9]{3})*";
    static readonly Regex Damage = new Regex(@"^(?:you lose|[a-z][a-z '–-]{1,44} loses) " + Amount + @" hitpoints?\b");
    static readonly Regex Attack = new Regex(@"^you (?:deal " + Amount + @" (?:points? of )?(?:[a-z]+ )?damage to |hit [a-z '–-]{2,42} for " + Amount + @" )");
    static readonly Regex Loot = new Regex(@"^loot of (?:an? |the )?([a-z '–-]{2,48}):");
    static readonly Regex Use = new Regex(@"^(?:using|you (?:use|used|drink|drank)) (?:(?:one of |the last of )?" +
        Amount + @" |an? |(?:the |your )?last |the )?");
    static readonly Regex Potion = new Regex(@"^(?:(?:small|strong|great|ultimate|supreme) )?(?:(?:health|mana|spirit|magic|berserk|mastermind|bullseye) )?potions?\b");
    static readonly Regex Rune = new Regex(@"^([a-z ]{3,35}) runes?\b");
    static readonly Regex Ammo = new Regex(@"\b(diamond arrow|burst arrow|bolt|arrow)s?\b");
    static readonly Regex Weapon = new Regex(@"\bwith your (sword|club|axe|crossbow|bow|wand|rod|fist|spear)s?\b");
    static readonly Regex Miss = new Regex(@"^(?:your (?:attack|shot|arrow|bolt) (?:misses|missed)\b|you (?:miss|missed) (?:your target\b|an? |the ))");
    static readonly Regex Block = new Regex(@"^(?:you block(?:ed)? (?:the |an? )?attack|your attack (?:was |is )?blocked|you (?:deal|take) no damage|your attack (?:deals|causes) no damage)\b");
    static readonly Regex Door = new Regex(@"^you (open|close) the door\b");
    static readonly Regex NoLoot = new Regex(@"^you (?:have )?looted (?:none|nothing|no|0)\b");
    static readonly Dictionary<string, int> Runes = new Dictionary<string, int>
    {
        { "intense healing", 1004 }, { "ultimate healing", 1005 },
        { "light magic missile", 1007 }, { "heavy magic missile", 1008 },
        { "convince creature", 1012 }, { "chameleon", 1014 }, { "fireball", 1015 },
        { "great fireball", 1016 }, { "fire bomb", 1017 }, { "explosion", 1018 },
        { "sudden death", 1021 }, { "fire field", 1025 }, { "poison field", 1026 },
        { "energy field", 1027 }, { "fire wall", 1028 }, { "destroy field", 1030 },
        { "cure poison", 1031 }, { "poison wall", 1032 }, { "energy wall", 1033 },
        { "soul fire", 1050 }, { "paralyze", 1054 }, { "paralyse", 1054 },
        { "energy bomb", 1055 }, { "stalagmite", 1077 }, { "disintegrate", 1078 },
        { "animate dead", 1083 }, { "magic wall", 1086 }, { "poison bomb", 1091 },
        { "wild growth", 1094 }, { "icicle", 1114 }, { "avalanche", 1115 },
        { "stone shower", 1116 }, { "thunderstorm", 1117 }, { "holy missile", 1130 },
        { "practise magic missile", 1168 }, { "lightest missile", 1179 },
        { "light stone shower", 1180 }
    };

    readonly Dictionary<string, int> custom = new Dictionary<string, int>(StringComparer.Ordinal);
    readonly Dictionary<string, int> tracks = new Dictionary<string, int>(StringComparer.Ordinal);
    // O mesmo efeito pode representar saques de espécies diferentes no mesmo horário.
    struct LogKey : IEquatable<LogKey>
    {
        public long Event;
        public string Species;
        public bool Equals(LogKey other) { return Event == other.Event && Species == other.Species; }
        public override bool Equals(object obj) { return obj is LogKey && Equals((LogKey)obj); }
        public override int GetHashCode()
        {
            return Event.GetHashCode() ^ (Species == null ? 0 : Species.GetHashCode());
        }
    }
    readonly Dictionary<LogKey, int> history = new Dictionary<LogKey, int>();
    readonly Dictionary<LogKey, int> occurrences = new Dictionary<LogKey, int>();
    readonly Queue<LogKey> order = new Queue<LogKey>();
    readonly Dictionary<int, double> last = new Dictionary<int, double>();
    bool primed;
    double health = -1;
    int latest = -1;

    // Só aceita chaves do catálogo local. As regras não podem indicar caminhos,
    // expressões regulares ou comandos a executar.
    public void Load(Catalog catalog)
    {
        var file = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SpellAudio", "eventos.txt"));
        if (file.Directory == null || !file.Directory.Exists) return;
        if ((file.Directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Use uma pasta local sem redirecionamento para eventos.txt.");
        if (!file.Exists) return;
        if (file.Length > 262144 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Confira o tamanho e a localização de eventos.txt.");
        try { Parse(catalog, File.ReadLines(file.FullName, new UTF8Encoding(false, true))); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Salve eventos.txt em UTF-8."); }
        catch (IOException) { throw new InvalidDataException("Não foi possível abrir eventos.txt. Confira o arquivo e tente novamente."); }
        catch (UnauthorizedAccessException) { throw new InvalidDataException("Sem acesso a eventos.txt. Confira as permissões e tente novamente."); }
    }

    internal void Parse(Catalog catalog, IEnumerable<string> lines)
    {
        int number = 0;
        foreach (var line in lines)
        {
            number++;
            var item = line.Trim();
            if (item.Length == 0 || item.StartsWith("#")) continue;
            int split = item.IndexOf('|');
            if (split < 1 || item.Length > 240) throw InvalidRule(number);
            string selector = item.Substring(0, split).Trim();
            string text = Normalize(item.Substring(split + 1));
            string mode = "";
            int colon = selector.IndexOf(':');
            if (colon >= 0)
            {
                mode = selector.Substring(0, colon).Trim().ToLowerInvariant();
                if (mode.Length == 0) throw InvalidRule(number);
                selector = selector.Substring(colon + 1).Trim();
            }
            int id, bed;
            if (!int.TryParse(selector, out id) || id < 0 || text.Length < 3) throw InvalidRule(number);
            if (mode == "musica" || mode == "música")
            {
                int index = -1;
                if (tracks.ContainsKey(text) || (id != 0 && !catalog.TryTrack(id, out index)))
                    throw InvalidRule(number);
                tracks.Add(text, index);
                continue;
            }
            if (custom.ContainsKey(text)) throw InvalidRule(number);
            if (mode == "ambiente" && catalog.Ambients.TryGetValue(id, out bed)) custom.Add(text, -bed);
            else if (mode == "arquivo" && catalog.LocalClips.ContainsKey(id)) custom.Add(text, -id);
            else if (mode.Length == 0 && catalog.Effects.ContainsKey(id)) custom.Add(text, id);
            else throw InvalidRule(number);
        }
    }

    static InvalidDataException InvalidRule(int number)
    {
        return new InvalidDataException("Confira a linha " + number +
            " de eventos.txt. Use um ID válido e uma frase sem duplicatas, separados por |.");
    }

    static string Normalize(string line)
    {
        return Space.Replace(line.Trim().ToLowerInvariant(), " ").TrimEnd('.', '!', ' ');
    }

    public void Reset()
    {
        primed = false;
        history.Clear();
        occurrences.Clear();
        order.Clear();
        latest = -1;
        last.Clear();
        health = -1;
        WeaponId = 0;
        battleAttack = 0;
        notices.Clear();
        noticesPrimed = false;
    }

    public int Health(double fraction, double time)
    {
        bool lost = fraction >= 0 && health >= 0 && health - fraction >= .003;
        health = fraction;
        return lost && Fresh(2008, time) ? (battleAttack == 0 ? 2008 : battleAttack) : 0;
    }

    bool Fresh(int group, double time)
    {
        double prior;
        double gap = group == 2771 || group == 2772 ? 1.5 : group == 2008 ? .32 : .18;
        if (last.TryGetValue(group, out prior) && time - prior < gap) return false;
        last[group] = time;
        return true;
    }

    // Não guarda o texto completo da linha nem a lista de itens do saque.
    // Uma correção do OCR no fim da mesma linha não gera um segundo som.
    public List<int> Observe(IEnumerable<string> lines, double time, bool emit = true)
    {
        var result = new List<int>();
        int newest = -1;
        occurrences.Clear();
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 360) continue;
            string line = Normalize(raw);
            var stamp = Stamp.Match(line);
            if (!stamp.Success) continue;
            string message = line.Substring(stamp.Length);
            int track, eventKey;
            int effect = Resolve(message, false, out track, out eventKey);
            if (eventKey == 0) continue;
            int seconds = int.Parse(stamp.Groups[1].Value) * 3600 + int.Parse(stamp.Groups[2].Value) * 60;
            if (stamp.Groups[3].Success) seconds += int.Parse(stamp.Groups[3].Value);
            if (!Older(seconds, newest)) newest = seconds;

            // Só o dano recebido pode ter sido tocado pela queda da barra.
            bool damage = (effect >= 2002 && effect <= 2012) || (effect >= 100 && effect <= 107);
            bool incoming = damage && message.StartsWith("you lose ", StringComparison.Ordinal);
            int group = damage ? (incoming ? 2008 : 0) : effect;
            var key = new LogKey { Event = ((long)seconds << 33) | (incoming ? 1L << 32 : 0) | (uint)eventKey };
            if (message.StartsWith("loot of ", StringComparison.Ordinal))
            {
                var loot = Loot.Match(message);
                if (loot.Success) key.Species = loot.Groups[1].Value.Trim();
            }
            int count, seen;
            occurrences.TryGetValue(key, out count);
            occurrences[key] = ++count;
            if (history.TryGetValue(key, out seen) && count <= seen) continue;
            if (seen == 0)
            {
                order.Enqueue(key);
                if (order.Count > 96) history.Remove(order.Dequeue());
            }
            history[key] = count;
            if (!emit || !primed || Older(seconds, latest) || seconds != newest) continue;
            if (track != NoTrackChange) MusicIndex = track;
            if (effect != 0 && result.Count < 4 && Fresh(group, time)) result.Add(effect);
            if (discoveries != null && key.Species != null && discoveries.First(key.Species) &&
                result.Count < 4 && Fresh(2771, time)) result.Add(2771);
        }
        // Compara com o quadro anterior, não com um máximo permanente. Assim,
        // um horário lido errado não bloqueia o resto da sessão.
        if (newest >= 0) latest = newest;
        primed = true;
        return result;
    }

    static bool Older(int seconds, int reference)
    {
        // Menor distância no relógio de 24 horas, inclusive na virada do dia.
        return reference >= 0 && (seconds - reference + 86400) % 86400 > 43200;
    }

    internal static int Identify(string text)
    {
        int notice = Notification(text);
        if (notice != 0) return notice;
        if (Miss.IsMatch(text)) return 12;
        if (Block.IsMatch(text)) return 20;
        var loot = Loot.Match(text);
        if (loot.Success)
        {
            int sound = CreatureSound(loot.Groups[1].Value);
            return sound == 0 ? 2632 : sound;
        }
        if (text.StartsWith("you looted ") || text.StartsWith("you have looted "))
            return NoLoot.IsMatch(text) ? 0 : 2793;
        var door = Door.Match(text);
        if (door.Success) return door.Groups[1].Value == "open" ? 2674 : 2675;
        if (text.StartsWith("you eat ")) return 2803;
        if (text.StartsWith("you lose ") && Regex.IsMatch(text, @"^you lose " + Amount + @" mana\b"))
            return 2010;
        if (Regex.IsMatch(text, @"^you (?:were |have been )?teleported\b")) return 2062;
        if (text.StartsWith("you are rooted")) return 2065;
        if (text.StartsWith("you are terrified")) return 2066;
        var use = Use.Match(text);
        if (use.Success)
        {
            string item = text.Substring(use.Length);
            if (Potion.IsMatch(item)) return 2787;
            var match = Rune.Match(item);
            int rune;
            if (match.Success && Runes.TryGetValue(match.Groups[1].Value, out rune))
                return rune;
        }
        if (text.StartsWith("you shoot ") || text.StartsWith("you fire "))
        {
            switch (Ammo.Match(text).Groups[1].Value)
            {
                case "diamond arrow": return 19;
                case "burst arrow": return 18;
                case "bolt": return 14;
                case "arrow": return 13;
            }
        }
        if (text.StartsWith("you attack ") || Attack.IsMatch(text) || Damage.IsMatch(text))
        {
            switch (Weapon.Match(text).Groups[1].Value)
            {
                case "sword": return 3;
                case "club": return 4;
                case "axe": return 5;
                case "crossbow": return 7;
                case "bow": return 6;
                case "wand": return 17;
                case "rod": return 16;
                case "fist": return 1;
                case "spear": return 15;
            }
            if (text.StartsWith("you attack ")) return 0;
            if (text.Contains("fire damage") || text.Contains("due to burning")) return 2002;
            if (text.Contains("energy damage")) return 2003;
            if (text.Contains("earth damage") || text.Contains("due to poison")) return 2004;
            if (text.Contains("ice damage")) return 2005;
            if (text.Contains("death damage")) return 2006;
            if (text.Contains("holy damage")) return 2007;
            if (text.Contains("life drain")) return 2009;
            if (text.Contains("drowning")) return 2011;
            if (text.Contains("bleeding")) return 2012;
            return 2008;
        }
        return 0;
    }

    // Os nomes visíveis indicam uma família provável, não um ID oficial da criatura.
    static readonly Dictionary<string, int> Families = BuildFamilies();
    static Dictionary<string, int> BuildFamilies()
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        Action<int, string> add = (id, list) => {
            foreach (var word in list.Split(' ')) names.Add(word, id);
        };
        add(2600, "frog toad salamander");
        add(2601, "shark leviathan kraken");
        add(2602, "crab lobster fish jellyfish seahorse");
        add(2603, "deepling");
        add(2604, "quara");
        add(2605, "bird parrot raven penguin eagle flamingo seagull ostrich owl");
        add(2606, "golem gargoyle construct automaton");
        add(2607, "demon diabolic hellspawn devil hellhound");
        add(2608, "dragon draken wyrm wyvern");
        add(2616, "pixie nymph fairy faun dryad");
        add(2617, "troll cyclops ogre");
        add(2620, "goblin");
        add(2621, "orc");
        add(2622, "werewolf werebear werefox wereboar werebadger werehyaena werelion werecrocodile");
        add(2625, "bear");
        add(2626, "rat rabbit mouse bat squirrel skunk badger deer hare raccoon");
        add(2627, "wolf dog hound fox warwolf");
        add(2628, "elephant mammoth");
        add(2629, "lion tiger panther lioness puma lynx jaguar");
        add(2630, "horse pony unicorn");
        add(2632, "minotaur dwarf elf pirate bandit hunter knight monk warlock smuggler");
        add(2633, "ghost phantom spectre wraith banshee");
        add(2634, "carniphila");
        add(2635, "hydra crocodile alligator");
        add(2636, "snake lizard cobra serpent");
        add(2637, "slime");
        add(2638, "undead skeleton zombie ghoul vampire mummy lich necromancer");
        add(2640, "spider wasp beetle bug roach larva maggot scarab scorpion centipede ant moth mosquito");
        add(2641, "rotworm");
        add(2644, "monkey ape kongra sibang merlkin");
        add(2742, "pig boar");
        add(2744, "sheep");
        add(2769, "chicken");
        add(2814, "cow bull");
        add(2815, "cat");
        return names;
    }

    public static int CreatureSound(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64) return 0;
        name = Normalize(name);
        if (!CreatureLabel.IsMatch(name)) return 0;
        if (name.StartsWith("a ", StringComparison.Ordinal)) name = name.Substring(2);
        else if (name.StartsWith("an ", StringComparison.Ordinal)) name = name.Substring(3);
        else if (name.StartsWith("the ", StringComparison.Ordinal)) name = name.Substring(4);
        if (name.StartsWith("you ", StringComparison.Ordinal) || name.StartsWith("your ", StringComparison.Ordinal)) return 0;
        switch (name)
        {
            case "earth elemental": return 2609;
            case "energy elemental": return 2610;
            case "fire elemental": return 2611;
            case "water elemental": return 2612;
            case "sea serpent": case "young sea serpent": return 2601;
            case "carrion worm": return 2641;
            case "spit nettle": case "carnivorous plant": case "mandrake": return 2634;
            case "demon skeleton": return 2638;
            case "giant": return 2617;
        }
        foreach (string word in name.Split(' '))
        {
            int id;
            if (Families.TryGetValue(word, out id)) return id;
        }
        return 0;
    }

    static int MonsterAttack(int sound)
    {
        switch (sound)
        {
            case 2606: return 107;
            case 2633: return 106;
            case 2609: case 2610: case 2611: case 2612: case 2616: return 105;
            case 2637: return 104;
            case 2607: case 2622: return 103;
            case 2601: case 2608: case 2626: case 2627: case 2635:
            case 2636: case 2640: case 2641: return 102;
            case 2602: case 2605: case 2625: case 2629: case 2638: case 2815: return 101;
            case 2617: case 2620: case 2621: case 2632: case 2644: return 100;
            default: return 0;
        }
    }

    // A lista de batalha não informa quem atacou. Com mais de uma espécie ou
    // uma linha ambígua, o som de dano volta a ser genérico.
    int battleAttack;
    public void Battle(IEnumerable<string> lines)
    {
        battleAttack = 0;
        string only = null;
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Length > 64) return;
            string label = Normalize(line);
            if (label == "battle" || label == "battle list" || label == "batalha") continue;
            if (only != null && only != label) return;
            only = label;
        }
        if (only != null) battleAttack = MonsterAttack(CreatureSound(only));
    }
}
