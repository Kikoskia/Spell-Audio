using System;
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
}
