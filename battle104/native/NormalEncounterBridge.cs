using System;
using System.Text.Json;

namespace HerosAdventureCoop.Battle;

// Map is the verified ROAMING map latched by the core snapshot ("rmap"), never the battle arena id.
internal readonly record struct NormalEncounter(int Map, int EnemyInstance, int EnemyTemplate);

internal static class NormalEncounterBridge
{
    internal const int LostForestMap = WildEncounter.LostForestRoamingMap;
    internal const int ViperTemplate = WildEncounter.ViperTemplate;
    internal const int BoarTemplate = WildEncounter.BoarTemplate;

    internal static bool IsSupportedWild(int roamingMap, int template) =>
        WildEncounter.Supported(roamingMap, template, false, 1, out _);

    internal static bool TryRead(string json, out NormalEncounter encounter) => TryRead(json, out encounter, out _);

    internal static bool TryRead(string json, out NormalEncounter encounter, out string reason)
    {
        encounter = default;
        reason = "invalid-snapshot";
        if (string.IsNullOrEmpty(json) || json.Length > 2048) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("v", out var version) || version.GetInt32() != 1 ||
                !root.TryGetProperty("rmap", out var rmap) ||
                !root.TryGetProperty("story", out var story) ||
                !root.TryGetProperty("outcome", out var outcome) || outcome.ValueKind != JsonValueKind.Null ||
                !root.TryGetProperty("actors", out var actors) || actors.ValueKind != JsonValueKind.Array)
                return false;
            int actorCount = actors.GetArrayLength();
            if (actorCount < 2 || actorCount > 12) { reason = "unsupported-actor-count-" + actorCount; return false; }
            int mapId = rmap.GetInt32();
            int mode = root.TryGetProperty("mode", out var modeValue) ? modeValue.GetInt32() : 0;
            bool isStory = story.GetBoolean();
            int aliveEnemies = 0;
            NormalEncounter first = default;
            foreach (var row in actors.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 16) return false;
                int team = row[2].GetInt32();
                int template = row[1].GetInt32();
                int instance = row[0].GetInt32();
                int alive = row[15].GetInt32();
                if (team != 1 || alive != 1) continue;
                if (!WildEncounter.Supported(mapId, template, isStory, mode, out reason))
                    return false;
                if (aliveEnemies++ == 0)
                    first = new NormalEncounter(mapId, instance, template);
            }
            if (aliveEnemies == 0) { reason = "no-alive-enemy"; return false; }
            encounter = first;
            reason = null;
            return true;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is FormatException)
        {
            reason = "invalid-snapshot:" + e.GetType().Name;
            return false;
        }
    }
}
