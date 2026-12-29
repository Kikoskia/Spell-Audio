using System;
using System.IO;
using System.Linq;

static class EventTests
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Run()
    {
        Check(!Target.InGame("") && !Target.InGame("RubinOT Client") &&
            !Target.InGame("RubinOT Client - Login") && !Target.InGame("RubinOT Client - Character List") &&
            !Target.InGame("Outra janela - Exemplo") && Target.InGame("RubinOT Client - Exemplo"),
            "O título da janela não foi validado.");
        var gate = new GameGate();
        Check(!gate.Observe(false, 0) && !gate.Observe(true, 1) && !gate.Observe(true, 1.03) &&
            gate.Observe(true, 1.15) && !gate.Observe(false, 1.16) && !gate.Observe(true, 1.2) &&
            !gate.Observe(false, 2), "Falha ao silenciar sem confirmação de jogo.");
        Check(Events.Identify("using one of 43 great fireball runes") == 1016 &&
            Events.Identify("using one of 5 avalanche runes") == 1115 &&
            Events.Identify("you use a fireball rune") == 1015 &&
            Events.Identify("loot of a pirate: a torch") != 2626, "Erro de correspondência entre termos parecidos.");
        var events = new Events();
        string old = "12:00:00 Loot of a dragon: nothing.";
        string hit = "12:00:01 You lose 17 hitpoints due to an attack by a rat.";
        Check(events.Observe(new[] { old }, 0).Count == 0, "O histórico disparou um efeito.");
        Check(events.Health(.8, .1) == 0 && events.Health(.75, .4) == 2008 &&
            events.Health(.85, .6) == 0, "Variação de vida incorreta.");
        Check(events.Observe(new[] { old, hit }, .5).Count == 0, "O dano foi contado duas vezes.");
        Check(events.Observe(new[] { "12:00:02 Your attack missed.", "12:00:03 Your attack was blocked.",
            "12:00:04 Loot of an orc: 1 gold coin." }, 3).SequenceEqual(new[] { 12, 20, 2621 }),
            "Falha na leitura de erro, bloqueio ou saque.");
        Check(events.Observe(new[] { "12:00:05 You advanced from Level 2 to Level 3.",
            "12:00:05 Using one of 3 mana potions...", "12:00:06 You fire an arrow.",
            "12:00:06 You hit a dragon for 75 hitpoints with your sword." }, 4)
            .SequenceEqual(new[] { 2772, 2787, 13, 3 }), "Progressão, item ou ataque incorreto.");
        Check(events.Observe(new[] { "12:00:06 You fire an arrow.", "Loot of a rat: gold.",
            "12:00:08 Exemplo: you attack a monster.", "12:00:10 You see an axe." }, 6).Count == 0,
            "Mensagem repetida ou ambígua aceita.");
        events.Reset();
        Check(events.Observe(new[] { hit }, 10).Count == 0 && events.Health(.1, 10) == 0,
            "O retorno à janela não deve tocar eventos antigos.");
        CheckLogHistory();
        CheckWording();
        CheckMessages();
        CheckCombat();
        CheckHistory();
    }

    static void CheckLogHistory()
    {
        var log = new Events();
        log.Observe(new[] { "23:59:59 Your attack missed." }, 0);
        const string shot = "00:00:00 You fire a diamond arrow.";
        Check(log.Observe(new[] { shot }, 1).SequenceEqual(new[] { 19 }), "Falha na virada do dia.");
        Check(log.Observe(new[] { shot, shot }, 1.5).SequenceEqual(new[] { 19 }) &&
            log.Observe(new[] { shot, shot }, 2).Count == 0, "A contagem de linhas idênticas falhou.");
        Check(log.Observe(new[] { "23:59:58 You fire a bolt.", shot }, 3).Count == 0,
            "Uma linha antiga foi reproduzida ao rolar o registro.");
        const string late = "00:00:01 You fire an arrow.";
        Check(log.Observe(new[] { late }, 4, false).Count == 0 &&
            log.Observe(new[] { late, "00:00:02 You fire an arrow." }, 4.01).SequenceEqual(new[] { 13 }),
            "Uma leitura atrasada tocou ou bloqueou um evento novo.");

        log.Reset();
        log.Observe(new[] { "18:32:05 Your attack missed." }, 0);
        Check(log.Observe(new[] { "12:32:06 You block the attack." }, 1).Count == 0 &&
            log.Observe(new[] { "12:32:07 You eat a fish." }, 2).SequenceEqual(new[] { 2803 }),
            "Um horário incorreto bloqueou os eventos seguintes.");
        log.Health(.9, 2);
        Check(log.Health(.8, 3) == 2008 && log.Observe(new[] {
            "12:32:08 You lose 10 hitpoints due to an attack by a rat.",
            "12:32:08 A rat loses 25 hitpoints due to your attack."
        }, 3.05).SequenceEqual(new[] { 2008 }), "Dano causado e dano sofrido foram confundidos.");
        Check(log.Observe(new[] { "12:32:08 A rat loses 25 hitpoints due to your attacK!" }, 4).Count == 0,
            "A releitura do mesmo dano gerou um segundo som.");
    }

    static void CheckWording()
    {
        Check(Events.Identify("loot of a giant spider: 2 gold coins") == 2640 &&
            Events.Identify("loot of a giant rat: nothing") == 2626 &&
            Events.Identify("using the last sudden death rune") == 1021 &&
            Events.Identify("you drank a great mana potion") == 2787 &&
            Events.Identify("you lose 1,234 hitpoints due to burning") == 2002,
            "Falha ao identificar criatura, item ou dano.");
        foreach (var line in new[] {
            "you looted none of the dropped items", "you have looted nothing", "you fire a crossbolt",
            "you attack a rat with your swordfish", "you lose 0 hitpoints", "you open the doorway",
            "using a potionnaire", "using a fireball runestone", "you lose , hitpoints"
        })
            Check(Events.Identify(line) == 0, "Correspondência indevida em " + line);
    }

    static void CheckMessages()
    {
        var monitor = new Events();
        monitor.Configure(null, "", false);
        const string notice = "New Bestiary entry unlocked!";
        Check(monitor.Notices(new[] { notice }, 0).Count == 0, "Um aviso antigo foi reproduzido.");
        monitor.Notices(new string[0], .1);
        monitor.Observe(new string[0], .1);
        Check(monitor.Notices(new[] { "New Bestiary", "entry unlocked!" }, .2).SequenceEqual(new[] { 2771 }),
            "A notificação de duas linhas não foi reconhecida.");
        Check(monitor.Observe(new[] { "12:03 Your Bestiary has been updated!" }, .35).Count == 0,
            "A mesma notificação tocou na tela e no log.");
        Check(monitor.Notices(new[] { notice }, 4).Count == 0,
            "O aviso tocou novamente enquanto estava visível.");
        Check(monitor.Notices(new[] { "Achievement unlocked: Test!" }, 5).SequenceEqual(new[] { 2772 }),
            "A conquista foi confundida com uma notificação comum.");
        Check(Events.Identify("congratulations! you earned the achievement test") == 2772 &&
            Events.Identify("parabéns! você subiu de nível") == 2772,
            "A saudação do aviso de conquista impediu o reconhecimento.");
        Check(monitor.Notices(new[] { notice }, 8, false).Count == 0 &&
            monitor.Notices(new[] { notice }, 10).Count == 0, "Uma leitura atrasada gerou som.");
        monitor.Reset();
        Check(monitor.Notices(new[] { "Level Up!" }, 15).Count == 0,
            "A retomada repetiu um aviso anterior.");
        foreach (string message in new[] {
            "you unlocked a new entry in your bestiary", "an entry in your quest log has been updated",
            "your bosstiary has been updated", "seu bestiário foi atualizado", "quest completed"
        }) Check(Events.Identify(message) == 2771, "Aviso de progresso não reconhecido em " + message);
        foreach (string message in new[] {
            "bestiary", "achievement list", "example: level up!", "your bestiary has no updates",
            "dragon", "you unlocked a house", "you reached level ground", "monk says: quest completed"
        }) Check(Events.Identify(message) == 0, "Aviso indevido em " + message);
    }

    static void CheckCombat()
    {
        Check(Events.CreatureSound("Dragon Lord") == 2608 && Events.CreatureSound("Demon Skeleton") == 2638 &&
            Events.CreatureSound("Werewolf") == 2622 && Events.CreatureSound("Fire Elemental") == 2611 &&
            Events.CreatureSound("Dragonfly") == 0 && Events.CreatureSound("Ratchet") == 0 &&
            Events.CreatureSound("Desconhecido") == 0 && Events.CreatureSound(null) == 0,
            "A classificação de criaturas confundiu os nomes.");
        var events = new Events();
        events.WeaponId = 3;
        events.Observe(new string[0], 0);
        Check(events.Observe(new[] {
            "10:00:01 A rat loses 34 hitpoints due to your attack.",
            "10:00:02 You lose 20 hitpoints due to an attack by a dragon."
        }, 1).SequenceEqual(new[] { 3, 102 }), "Ataque próprio e ataque recebido foram confundidos.");
        Check(events.Observe(new[] {
            "10:00:03 A rat loses 18 hitpoints due to a fire damage attack.",
            "10:00:04 You attack a rat with your axe."
        }, 2).SequenceEqual(new[] { 2002, 5 }), "A arma sugerida substituiu uma pista explícita.");
        events.Battle(new[] { "Battle", "Dragon", "Dragon" });
        events.Health(.95, 3);
        Check(events.Health(.9, 4) == 102 &&
            events.Observe(new[] { "10:00:05 You lose 5 hitpoints." }, 4.05).Count == 0,
            "A queda da barra repetiu o dano recebido.");
        events.Battle(new[] { "Rat", "Dragon" });
        Check(events.Observe(new[] { "10:00:05 You lose 5 hitpoints." }, 4.7).Count == 0,
            "Uma mudança na lista de batalha repetiu o mesmo golpe.");
        Check(events.Health(.8, 5) == 2008, "A lista ambígua gerou um atacante.");
        events.WeaponId = 5;
        events.Observe(new[] { "10:00:06 You hit a dragon for 12 hitpoints." }, 5.2);
        events.WeaponId = 3;
        Check(events.Observe(new[] { "10:00:06 You hit a dragon for 12 hitpoints." }, 5.7).Count == 0,
            "Uma troca de arma repetiu a última linha de ataque.");
        events.Battle(new[] { "Dragon" });
        events.Battle(new string[0]);
        Check(events.Health(.6, 6) == 2008, "A pista anterior ficou ativa depois de sumir.");
        events.Reset();
        Check(events.WeaponId == 0 && events.Health(.1, 7) == 0, "A pausa preservou um ataque antigo.");
    }

    static void CheckHistory()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sa-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(folder)) throw new IOException("A pasta temporária já existe.");
        var state = new Discovery.Ledger(folder);
        try
        {
            var events = new Events();
            events.Configure(null, new Discovery("Exemplo", state));
            events.Observe(new[] { "10:00 Loot of a bear: gold." }, 0);
            Check(!Directory.Exists(folder), "Uma linha anterior à sessão salvou um registro.");
            // Várias espécies usam a mesma gravação. A linha antiga já saiu do recorte.
            var loot = new Events();
            loot.Observe(new[] { "10:00 Loot of a rat: nothing." }, 0);
            Check(loot.Observe(new[] { "10:00 Loot of a giant rat: gold." }, 1)
                .SequenceEqual(new[] { 2626 }), "Duas espécies diferentes foram tratadas como um só saque.");
            Check(loot.Observe(new[] { "10:00 Loot of a giant rat: 2 gold coins." }, 2).Count == 0,
                "Uma correção na lista de itens repetiu o som de saque.");
            Check(events.Observe(new[] { "10:01 Loot of a dragon: gold." }, 1)
                .SequenceEqual(new[] { 2608, 2771 }), "O primeiro saque local não gerou aviso.");
            Check(events.Observe(new[] { "10:02 Loot of a dragon: nothing." }, 3)
                .SequenceEqual(new[] { 2608 }), "O mesmo saque foi anunciado como novo.");
            events.Reset();
            events.Observe(new string[0], 4);
            Check(events.Observe(new[] { "10:03 Loot of a dragon: gold." }, 5)
                .SequenceEqual(new[] { 2608 }), "A pausa apagou a primeira observação.");
            state.Pending.Wait();
            string path = Path.Combine(folder, "historico-v1.dat");
            Check(!state.Unavailable && new FileInfo(path).Length == 16,
                "O histórico não contém somente um identificador de 16 bytes.");
            state = new Discovery.Ledger(folder);
            Check(!new Discovery("EXEMPLO", state).First("Dragon") &&
                new Discovery("Outro", state).First("Dragon"), "Os personagens compartilharam o histórico.");
            state.Pending.Wait();
            Check(!state.Unavailable && new FileInfo(path).Length == 32, "Erro ao atualizar o histórico.");
            using (var file = new BinaryWriter(File.Create(path)))
                for (int i = 0; i < 4096; i++) file.Write(Guid.NewGuid().ToByteArray());
            state = new Discovery.Ledger(folder);
            new Discovery("Exemplo", state).First("Wolf");
            state.Pending.Wait();
            Check(!state.Unavailable && new FileInfo(path).Length == 65536,
                "O histórico ultrapassou o limite de 64 KiB.");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            state = new Discovery.Ledger(folder);
            Check(state.Unavailable && new Discovery("Teste", state).First("Dragon") &&
                new FileInfo(path).Length == 3, "Um histórico inválido foi sobrescrito.");
            events.Configure(null, "Teste", false);
            events.Observe(new string[0], 10);
            Check(events.Observe(new[] { "10:06 Loot of a wolf: gold." }, 11)
                .SequenceEqual(new[] { 2627 }), "O histórico desligado gerou um aviso de primeiro saque.");
        }
        finally
        {
            state.Pending.Wait();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
