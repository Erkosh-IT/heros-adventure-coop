using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace HerosAdventureCoop;

// Only authenticated Host snapshots reach this presenter. Text and button eligibility
// come from that same snapshot. Input still goes through the native action gate.
internal sealed class JoinBattleView
{
    internal static string VolunteerKeyLabel { get; set; } = "V";
    internal string Turn, Host, Join, Enemy, Status, Ticket;
    internal bool Terminal;
    internal string[] Options = Array.Empty<string>();
    internal int EnemyId;
    internal string EnemyName;
    private readonly Dictionary<int, string> enemyNames = new();

    private string TargetName(int id) => enemyNames.TryGetValue(id, out var n) ? n : id == EnemyId ? EnemyName : null;

    internal string CommandLabel(string command)
    {
        if (command == "wait") return "Wait";
        if (command == null || command.Length > 48) return null;
        var parts=command.Split(':');
        if (parts.Length == 2 && parts[0] == "attack" &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int basicTarget) &&
            FormattableString.Invariant($"attack:{basicTarget}") == command &&
            TargetName(basicTarget) is { } basicName)
            return "Attack " + basicName;
        if (parts.Length == 3 && parts[0] == "attack" &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int skillTarget) &&
            int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int skill) && skill > 0 &&
            FormattableString.Invariant($"attack:{skillTarget}:{skill}") == command &&
            TargetName(skillTarget) is { } targetName)
            return skill switch {
                40201 => "Skill 40201 on " + targetName,
                40202 => "Luohan Fist on " + targetName,
                _ => FormattableString.Invariant($"Skill {skill} on {targetName}")
            };
        if (parts.Length == 3 && parts[0] == "move" &&
            int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int x) &&
            int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int y) &&
            FormattableString.Invariant($"move:{x}:{y}") == command)
            return FormattableString.Invariant($"Move to ({x}, {y})");
        return null;
    }

    internal static JoinBattleView Read(Guid encounter, string state, string gate)
    {
        if (string.IsNullOrEmpty(state) || state.Length > 2048) return null;
        try
        {
            using var doc = JsonDocument.Parse(state);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != 1) return null;
            var rows = root.GetProperty("actors");
            if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() < 2 || rows.GetArrayLength() > 12) return null;
            var ids = new HashSet<int>();
            var view = new JoinBattleView();
            int? turn = root.GetProperty("turn").ValueKind == JsonValueKind.Null ? null : root.GetProperty("turn").GetInt32();
            string turnName = null;
            bool enemyAliveSelected = false;
            int allyIndex = 0;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 16) return null;
                int id = row[0].GetInt32(), team = row[2].GetInt32(), alive = row[15].GetInt32();
                if (!ids.Add(id)) return null;
                bool mine = team == 0 && id == -1;
                bool ally = team == 0 && id > 0;
                bool foe = team == 1 && id > 0;
                if (!mine && !ally && !foe) return null;
                string name = mine ? "You" : ally ? (++allyIndex == 1 ? "Host" : "Ally " + id.ToString(CultureInfo.InvariantCulture)) : id switch {
                    20047 => "Shopkeeper",
                    20841 => "Doctor",
                    _ => "Enemy " + id.ToString(CultureInfo.InvariantCulture)
                };
                string line = FormattableString.Invariant($"{name}   {row[6].GetInt32()} / {row[7].GetInt32()} HP     ({row[4].GetInt32()}, {row[5].GetInt32()})");
                if (mine)
                {
                    if (view.Join != null) return null;
                    view.Join = line;
                }
                else if (ally)
                {
                    view.Host ??= line;
                }
                else
                {
                    view.enemyNames[id] = name;
                    if (view.Enemy == null || (!enemyAliveSelected && alive == 1))
                    {
                        view.Enemy = line;
                        view.EnemyId = id;
                        view.EnemyName = name;
                        enemyAliveSelected = alive == 1;
                    }
                }
                if (id == turn) turnName = name;
            }
            if (view.Host == null || view.Enemy == null || (turn != null && turnName == null)) return null;
            var outcome = root.GetProperty("outcome");
            if (outcome.ValueKind != JsonValueKind.Null)
            {
                string result = outcome.GetString();
                view.Turn = result switch { "Win" => "Victory", "Lose" => "Defeat", _ => "Battle ended" };
                view.Terminal = true;
                view.Status = "Host confirmed the battle result.";
                view.Join ??= "You  ·  Spectating";
                return view;
            }
            view.Turn = turnName == "You" ? "Your turn" : turnName == null ? "Changing turns" : turnName + "'s turn";
            view.Status = "Waiting for the next turn.";
            if (view.Join == null)
            {
                view.Join = "You  ·  Spectating";
                view.Status = "Press " + VolunteerKeyLabel + " to volunteer your fighter.";
                return view;
            }
            if (encounter == Guid.Empty || string.IsNullOrEmpty(gate)) return view;
            using var auth = JsonDocument.Parse(gate);
            var g = auth.RootElement;
            if (g.GetProperty("Host").GetBoolean() || !g.GetProperty("Encounter").TryGetGuid(out var owner) || owner != encounter) return view;
            switch (g.GetProperty("State").GetString())
            {
                case "Offered" when turn == -1:
                    var ticket = g.GetProperty("Ticket").GetString();
                    if (string.IsNullOrEmpty(ticket) || ticket.Length > 256 || g.GetProperty("Error").ValueKind != JsonValueKind.Null) return view;
                    if (!g.TryGetProperty("Options", out var items) || items.ValueKind != JsonValueKind.Array ||
                        items.GetArrayLength() < 1 || items.GetArrayLength() > 96) return view;
                    var commands = new List<string>();
                    foreach(var item in items.EnumerateArray())
                    {
                        string cmd = item.GetString();
                        if (view.CommandLabel(cmd) == null || commands.Contains(cmd)) return view;
                        commands.Add(cmd);
                    }
                    view.Options = commands.ToArray();
                    view.Ticket = ticket;
                    view.Status = view.Options.Length == 1 ? "One available action." : "Choose an available action.";
                    break;
                case "Requested":
                case "Applying":
                    view.Status = "Action submitted. Awaiting Host.";
                    break;
                case "Confirmed": view.Status = "Host confirmed your action."; break;
                case "Held": view.Status = "Action on hold. No action will be replayed."; break;
            }
            return view;
        }
        catch (Exception e) when (e is JsonException || e is KeyNotFoundException || e is InvalidOperationException || e is FormatException || e is OverflowException)
        {
            return null;
        }
    }
}
