using System;
using System.Collections.Generic;

internal static class CharacterSnapshotTests
{
    internal static void Run(Action<bool, string> need)
    {
        var source = SyntheticCharacterSnapshot.Create(
            "synthetic-join-character", 120, 115, 40, 31,
            new[]
            {
                new KeyValuePair<string, int>("synthetic-strength", 18),
                new KeyValuePair<string, int>("synthetic-defense", 12)
            },
            new[] { new KeyValuePair<int, int>(40201, 1), new KeyValuePair<int, int>(40202, 3) },
            new[] { new KeyValuePair<string, int>("synthetic-weapon-power", 6) },
            new[] { new KeyValuePair<string, string>("synthetic-quest-stage", "before") });
        var fighter = source with { CurrentHp = 120, CurrentEp = 40 };
        var selected = new[]
        {
            "identity", "max-hp", "current-hp", "max-ep", "current-ep",
            "attributes", "learned-skills", "equipment-modifiers", "progression",
            "attribute:synthetic-strength", "attribute:unsupported"
        };
        var comparison = CharacterSnapshotComparison.Compare(
            source, fighter, selected, new[] { "current-hp", "current-ep" });
        need(comparison.ExpectedChanges.Count == 2 && comparison.UnclassifiedChanges.Count == 0,
            "character identity, HP, EP, attributes, skills and equipment compare cleanly");

        var changed = fighter with
        {
            LearnedSkills = new Dictionary<int, int> { [40201] = 2, [40202] = 3 },
            EquipmentModifiers = new Dictionary<string, int> { ["synthetic-weapon-power"] = 9 },
            Progression = new Dictionary<string, string> { ["synthetic-quest-stage"] = "after" }
        };
        comparison = CharacterSnapshotComparison.Compare(
            fighter, changed, new[] { "learned-skills", "equipment-modifiers", "progression" },
            new[] { "equipment-modifiers", "progression" });
        need(comparison.ExpectedChanges.Count == 2 &&
            comparison.UnclassifiedChanges.Count == 1 &&
            comparison.UnclassifiedChanges[0].Name == "learned-skills",
            "skill-rank and progression changes are classified by field");

        var missing = fighter with
        {
            Attributes = new Dictionary<string, int> { ["synthetic-strength"] = 18 }
        };
        comparison = CharacterSnapshotComparison.Compare(
            fighter, missing, new[] { "attributes", "attribute:unsupported" }, Array.Empty<string>());
        need(comparison.UnclassifiedChanges.Count == 1 &&
            comparison.UnclassifiedChanges[0].Name == "attributes" &&
            comparison.UnclassifiedChanges[0].Before.Contains("synthetic-defense=12") &&
            comparison.UnclassifiedChanges[0].After == "synthetic-strength=18",
            "unsupported or missing attributes remain explicit");

        need(CharacterSnapshotComparison.Compare(
                source, fighter, new[] { "identity", "max-hp", "attributes" },
                Array.Empty<string>()).Changes.Count == 0,
            "unchanged fields do not become hash-only corruption findings");
    }
}
