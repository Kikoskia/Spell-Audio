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

sealed class Events
{
    static readonly Regex Stamp = new Regex(@"^(?:[01]?\d|2[0-3]):[0-5]\d(?::[0-5]\d)?\s+");
    static readonly Regex Space = new Regex(@"\s+");
    static readonly Regex Damage = new Regex(@"^(?:you lose|(?:an? |the )?[a-z '–-]{2,42} loses) [0-9,.]+ hitpoints?\b");
    static readonly Regex Attack = new Regex(@"^you (?:deal [0-9,.]+ (?:points? of )?(?:[a-z]+ )?damage to |hit [a-z '–-]{2,42} for [0-9,.]+ )");
    static readonly Regex Loot = new Regex(@"^loot of (?:an? |the )?([a-z '–-]{2,48}):");
    static readonly Regex Use = new Regex(@"^(?:using (?:one of |the last of )?[0-9,.]*\s*|you (?:use|used|drink|drank) (?:an? |the |your last )?)");
    static readonly Regex Miss = new Regex(@"^(?:your (?:attack|shot|arrow|bolt) (?:misses|missed)|you (?:miss|missed) (?:your target|an? |the ))");
    static readonly Regex Block = new Regex(@"^(?:you block(?:ed)? (?:the |an? )?attack|your attack (?:was |is )?blocked|you (?:deal|take) no damage|your attack (?:deals|causes) no damage)");
    static readonly Regex Progress = new Regex(@"^you (?:advanced (?:from|to|in)|have advanced|gained a level|earned the achievement|have earned the achievement)\b");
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
    readonly HashSet<int> history = new HashSet<int>();
    readonly Queue<int> order = new Queue<int>();
    readonly Dictionary<int, double> last = new Dictionary<int, double>();
    bool primed;
    double health = -1;

    // Só aceita chaves do catálogo local. As regras não podem indicar caminhos,
    // expressões regulares ou comandos a executar.
    public void Load(Catalog catalog)
    {
        var file = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SpellAudio", "eventos.txt"));
        if (!file.Exists) return;
        if (file.Length > 262144 || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Confira o tamanho e a localização de eventos.txt.");
        Parse(catalog, File.ReadLines(file.FullName, Encoding.UTF8));
    }

    internal void Parse(Catalog catalog, IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var item = line.Trim();
            if (item.Length == 0 || item.StartsWith("#")) continue;
            int split = item.IndexOf('|');
            if (split < 1 || item.Length > 240) throw InvalidRule();
            string selector = item.Substring(0, split).Trim();
            bool clip = selector.StartsWith("arquivo:", StringComparison.OrdinalIgnoreCase);
            if (clip) selector = selector.Substring(8);
            string text = Normalize(item.Substring(split + 1));
            int id;
            if (!int.TryParse(selector, out id) || id < 1 || text.Length < 3 ||
                (clip ? !catalog.LocalClips.ContainsKey(id) : !catalog.Effects.ContainsKey(id)) ||
                custom.ContainsKey(text)) throw InvalidRule();
            custom.Add(text, clip ? -id : id);
        }
    }

    static InvalidDataException InvalidRule()
    {
        return new InvalidDataException("Confira os IDs e as frases em eventos.txt. Use uma regra por linha, sem duplicatas.");
    }

    static string Normalize(string line)
    {
        return Space.Replace(line.Trim().ToLowerInvariant(), " ").TrimEnd('.', '!', ' ');
    }

    public void Reset()
    {
        primed = false;
        history.Clear();
        order.Clear();
        last.Clear();
        health = -1;
    }

    public int Health(double fraction, double time)
    {
        bool lost = fraction >= 0 && health >= 0 && health - fraction >= .003;
        health = fraction;
        return lost && Fresh(2008, time) ? 2008 : 0;
    }

    bool Fresh(int effect, double time)
    {
        // Uma queda da barra e a respectiva linha do log podem chegar em momentos distintos.
        int group = effect >= 2002 && effect <= 2012 ? 2008 : effect;
        double prior;
        if (last.TryGetValue(group, out prior) && time - prior < (group == 2008 ? .32 : .18)) return false;
        last[group] = time;
        return true;
    }

    // A primeira leitura serve de referência. Guardamos só resumos numéricos
    // das últimas linhas para não reproduzir o histórico ao retomar.
    public List<int> Observe(IEnumerable<string> lines, double time)
    {
        var result = new List<int>();
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 360) continue;
            string line = Normalize(raw);
            var stamp = Stamp.Match(line);
            if (!stamp.Success) continue;
            string message = line.Substring(stamp.Length);
            int effect;
            if (!custom.TryGetValue(message, out effect)) effect = Identify(message);
            if (effect == 0) continue;
            int key = line.GetHashCode();
            if (!history.Add(key)) continue;
            order.Enqueue(key);
            if (order.Count > 96) history.Remove(order.Dequeue());
            if (primed && result.Count < 4 && Fresh(effect, time)) result.Add(effect);
        }
        primed = true;
        return result;
    }

    internal static int Identify(string text)
    {
        if (Progress.IsMatch(text)) return 2772;
        if (Miss.IsMatch(text)) return 12;
        if (Block.IsMatch(text)) return 20;
        var loot = Loot.Match(text);
        if (loot.Success) return Death(loot.Groups[1].Value);
        if (text.StartsWith("you looted ") || text.StartsWith("you have looted ")) return 2793;
        if (text.StartsWith("you open the door")) return 2674;
        if (text.StartsWith("you close the door")) return 2675;
        if (text.StartsWith("you eat ")) return 2803;
        var use = Use.Match(text);
        if (use.Success)
        {
            if (text.Contains("potion")) return 2787;
            int end = text.IndexOf(" rune", StringComparison.Ordinal);
            int rune;
            if (end > use.Length && Runes.TryGetValue(text.Substring(use.Length, end - use.Length).Trim(), out rune))
                return rune;
        }
        if (text.StartsWith("you shoot ") || text.StartsWith("you fire "))
        {
            if (text.Contains("diamond arrow")) return 19;
            if (text.Contains("burst arrow")) return 18;
            if (text.Contains("bolt")) return 14;
            if (text.Contains("arrow")) return 13;
        }
        if (text.StartsWith("you attack ") || Attack.IsMatch(text) || Damage.IsMatch(text))
        {
            if (text.Contains("with your sword")) return 3;
            if (text.Contains("with your club")) return 4;
            if (text.Contains("with your axe")) return 5;
            if (text.Contains("with your crossbow")) return 7;
            if (text.Contains("with your bow")) return 6;
            if (text.Contains("with your wand")) return 17;
            if (text.Contains("with your rod")) return 16;
            if (text.Contains("with your fist")) return 1;
            if (text.Contains("with your spear")) return 15;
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

    // A mensagem de saque permite estimar a família da criatura. Não há ID
    // do monstro nem confirmação de quem desferiu o golpe final.
    static int Death(string name)
    {
        if (name.Contains("dragon")) return 2608;
        if (name.Contains("demon")) return 2607;
        if (Regex.IsMatch(name, @"\borc\b")) return 2621;
        if (name.Contains("goblin")) return 2620;
        if (name.Contains("troll") || name.Contains("cyclops") || name.Contains("giant")) return 2617;
        if (name.Contains("minotaur")) return 2632;
        if (name.Contains("golem")) return 2606;
        if (name.Contains("quara")) return 2604;
        if (name.Contains("deepling")) return 2603;
        if (name.Contains("bear")) return 2625;
        if (name.Contains("wolf") || name.Contains("dog")) return 2627;
        if (Regex.IsMatch(name, @"\b(rat|rabbit|mouse)\b")) return 2626;
        if (name.Contains("lion") || name.Contains("tiger")) return 2629;
        if (name.Contains("slime")) return 2637;
        if (name.Contains("rotworm") || name.Contains("carrion worm")) return 2641;
        if (name.Contains("spider") || name.Contains("wasp") || name.Contains("beetle")) return 2640;
        if (name.Contains("ghost") || name.Contains("phantom")) return 2633;
        if (name.Contains("skeleton") || name.Contains("zombie") || name.Contains("ghoul") ||
            name.Contains("vampire") || name.Contains("mummy")) return 2638;
        if (name.Contains("snake") || name.Contains("lizard")) return 2636;
        if (name.Contains("hydra") || name.Contains("crocodile")) return 2635;
        if (name.Contains("frog")) return 2600;
        if (name.Contains("bird") || name.Contains("chicken")) return 2605;
        if (Regex.IsMatch(name, @"\b(monkey|ape)\b")) return 2644;
        if (name.Contains("fire elemental")) return 2611;
        if (name.Contains("water elemental")) return 2612;
        if (name.Contains("earth elemental")) return 2609;
        if (name.Contains("energy elemental")) return 2610;
        return 2632;
    }
}
