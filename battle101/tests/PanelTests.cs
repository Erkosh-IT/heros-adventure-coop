using System;
using System.IO;
using System.Text.Json;
using HerosAdventureCoop;

internal static class PanelTests
{
    private static int passed;
    private static void Check(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException(scenario);
        Console.WriteLine("PASS " + scenario);
        passed++;
    }

    public static void Main(string[] args)
    {
        var dir = args[0];
        using var offer = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "npc99-055-Join", "readback.json")));
        using var confirmed = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "npc99-058-Join", "readback.json")));
        var battle = offer.RootElement.GetProperty("Battle");
        var encounter = battle.GetProperty("Invitation").GetGuid();
        string state = battle.GetProperty("RemoteState").GetString();
        string gate = battle.GetProperty("ActionGate").GetString().Insert(1, "\"Options\":[\"wait\"],");
        var ui = JoinBattleView.Read(encounter, state, gate);
        Check(ui.Turn == "Your turn" && ui.Ticket != null, "signed native per-turn offer is actionable");
        Check(ui.Host.Contains("138") && ui.Join.Contains("138") && ui.Enemy.Contains("Shopkeeper") && ui.Enemy.Contains("68"), "three native roster rows and current HP");
        Check(JoinBattleView.Read(Guid.NewGuid(), state, gate).Ticket == null, "offer for a different fight is disabled");
        Check(JoinBattleView.Read(encounter, state, null).Ticket == null, "no authenticated offer disables input");
        Check(JoinBattleView.Read(encounter, "{", gate) == null, "truncated state clears the presentation");
        var next = confirmed.RootElement.GetProperty("Battle");
        var after = JoinBattleView.Read(encounter, next.GetProperty("RemoteState").GetString(), next.GetProperty("ActionGate").GetString());
        Check(after.Ticket == null && after.Status.Contains("confirmed", StringComparison.OrdinalIgnoreCase), "Host confirmation removes Wait");
        var terminal = File.ReadAllLines(Path.Combine(dir, "npc99-062-Join", "BepInEx.log"));
        var closed = Array.FindLast(terminal, line => line.Contains("BATTLE100 CLOSED", StringComparison.Ordinal) && line.Contains("native={", StringComparison.Ordinal));
        var final = JoinBattleView.Read(Guid.Empty, closed.Substring(closed.IndexOf("native=", StringComparison.Ordinal) + 7), gate);
        Check(final.Terminal && final.Turn == "Defeat" && final.Ticket == null, "terminal snapshot shows actual defeat without an action");
        Console.WriteLine($"{passed} Join panel tests passed");
    }
}
