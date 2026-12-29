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
    }
}
