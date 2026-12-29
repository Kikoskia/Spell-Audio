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
    readonly Dictionary<long, int> history = new Dictionary<long, int>();
    readonly Dictionary<long, int> occurrences = new Dictionary<long, int>();
    readonly Queue<long> order = new Queue<long>();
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
        catch (IOException) { throw new InvalidDataException("Não foi possível abrir eventos.txt. Confira o arquivo ou pule o Server Log."); }
        catch (UnauthorizedAccessException) { throw new InvalidDataException("Sem acesso a eventos.txt. Confira as permissões ou pule o Server Log."); }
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
            bool clip = selector.StartsWith("arquivo:", StringComparison.OrdinalIgnoreCase);
            if (clip) selector = selector.Substring(8);
            string text = Normalize(item.Substring(split + 1));
            int id;
            if (!int.TryParse(selector, out id) || id < 1 || text.Length < 3 ||
                (clip ? !catalog.LocalClips.ContainsKey(id) : !catalog.Effects.ContainsKey(id)) ||
                custom.ContainsKey(text)) throw InvalidRule(number);
            custom.Add(text, clip ? -id : id);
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
    }

    public int Health(double fraction, double time)
    {
        bool lost = fraction >= 0 && health >= 0 && health - fraction >= .003;
        health = fraction;
        return lost && Fresh(2008, time) ? 2008 : 0;
    }

    bool Fresh(int group, double time)
    {
        double prior;
        if (last.TryGetValue(group, out prior) && time - prior < (group == 2008 ? .32 : .18)) return false;
        last[group] = time;
        return true;
    }

    // Guarda só o horário, o efeito, o sentido do dano e a contagem de linhas.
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
            int effect;
            if (!custom.TryGetValue(message, out effect)) effect = Identify(message);
            if (effect == 0) continue;
            int seconds = int.Parse(stamp.Groups[1].Value) * 3600 + int.Parse(stamp.Groups[2].Value) * 60;
            if (stamp.Groups[3].Success) seconds += int.Parse(stamp.Groups[3].Value);
            if (!Older(seconds, newest)) newest = seconds;

            // Só o dano recebido pode ter sido tocado pela queda da barra.
            bool damage = effect >= 2002 && effect <= 2012;
            bool incoming = damage && message.StartsWith("you lose ", StringComparison.Ordinal);
            int group = damage ? (incoming ? 2008 : 0) : effect;
            long key = ((long)seconds << 33) | (incoming ? 1L << 32 : 0) | (uint)effect;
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
            if (emit && primed && !Older(seconds, latest) && seconds == newest &&
                result.Count < 4 && Fresh(group, time)) result.Add(effect);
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
        if (Progress.IsMatch(text)) return 2772;
        if (Miss.IsMatch(text)) return 12;
        if (Block.IsMatch(text)) return 20;
        var loot = Loot.Match(text);
        if (loot.Success) return Death(loot.Groups[1].Value);
        if (text.StartsWith("you looted ") || text.StartsWith("you have looted "))
            return NoLoot.IsMatch(text) ? 0 : 2793;
        var door = Door.Match(text);
        if (door.Success) return door.Groups[1].Value == "open" ? 2674 : 2675;
        if (text.StartsWith("you eat ")) return 2803;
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

    // A mensagem de saque permite estimar a família da criatura. Não há ID
    // do monstro nem confirmação de quem desferiu o golpe final.
    static int Death(string name)
    {
        if (Regex.IsMatch(name, @"\bdragon\b")) return 2608;
        if (name.Contains("demon")) return 2607;
        if (Regex.IsMatch(name, @"\borc\b")) return 2621;
        if (name.Contains("goblin")) return 2620;
        if (name.Contains("troll") || name.Contains("cyclops")) return 2617;
        if (name.Contains("minotaur")) return 2632;
        if (name.Contains("golem")) return 2606;
        if (name.Contains("quara")) return 2604;
        if (name.Contains("deepling")) return 2603;
        if (Regex.IsMatch(name, @"\bbear\b")) return 2625;
        if (name.Contains("wolf") || name.Contains("dog")) return 2627;
        if (Regex.IsMatch(name, @"\b(rat|rabbit|mouse)\b")) return 2626;
        if (Regex.IsMatch(name, @"\b(lion|tiger)\b")) return 2629;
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
        if (Regex.IsMatch(name, @"\bgiant\b")) return 2617;
        return 2632;
    }
}
