using System;
using System.Text.Json;

namespace HerosAdventureCoop.Battle;

internal readonly record struct NormalEncounter(int Map, int EnemyInstance, int EnemyTemplate);

internal static class NormalEncounterBridge
{
    internal const int LostForestMap = 10190;
    internal const int PoisonousScorpionTemplate = 30126;
    internal const int ViperTemplate = 30127;

    internal static bool IsSupportedWild(int map, int template)
    {
        return map == LostForestMap &&
            template is PoisonousScorpionTemplate or ViperTemplate;
    }

    internal static bool TryRead(string json, out NormalEncounter encounter)
    {
        encounter = default;
        if (string.IsNullOrEmpty(json) || json.Length > 1050) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("v", out var version) ||
                version.GetInt32() != 1 ||
                !root.TryGetProperty("map", out var map) ||
                !root.TryGetProperty("story", out var story) ||
                story.GetBoolean() ||
                !root.TryGetProperty("outcome", out var outcome) ||
                outcome.ValueKind != JsonValueKind.Null ||
                !root.TryGetProperty("actors", out var actors) ||
                actors.ValueKind != JsonValueKind.Array)
                return false;
            var mapId = map.GetInt32();
            foreach (var row in actors.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 16) return false;
                int team = row[2].GetInt32();
                int template = row[1].GetInt32();
                int instance = row[0].GetInt32();
                int alive = row[15].GetInt32();
                if (team == 1 && alive == 1 &&
                    IsSupportedWild(mapId, template))
                {
                    encounter = new NormalEncounter(mapId, instance, template);
                    return true;
                }
            }
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
