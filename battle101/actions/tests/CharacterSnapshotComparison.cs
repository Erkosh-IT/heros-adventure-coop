using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

internal sealed record SyntheticCharacterSnapshot(
    string Identity,
    int MaxHp,
    int CurrentHp,
    int MaxEp,
    int CurrentEp,
    IReadOnlyDictionary<string, int> Attributes,
    IReadOnlyDictionary<int, int> LearnedSkills,
    IReadOnlyDictionary<string, int> EquipmentModifiers,
    IReadOnlyDictionary<string, string> Progression)
{
    internal static SyntheticCharacterSnapshot Create(
        string identity, int maxHp, int currentHp, int maxEp, int currentEp,
        IEnumerable<KeyValuePair<string, int>> attributes,
        IEnumerable<KeyValuePair<int, int>> skills,
        IEnumerable<KeyValuePair<string, int>> equipment,
        IEnumerable<KeyValuePair<string, string>> progression)
    {
        return new SyntheticCharacterSnapshot(identity, maxHp, currentHp, maxEp, currentEp,
            Copy(attributes), Copy(skills), Copy(equipment), Copy(progression));
    }

    private static IReadOnlyDictionary<TKey, TValue> Copy<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> values) where TKey : notnull
    {
        return new ReadOnlyDictionary<TKey, TValue>(
            values.ToDictionary(value => value.Key, value => value.Value));
    }
}

internal sealed record SnapshotFieldChange(string Name, string Before, string After, bool Expected);

internal sealed class SnapshotComparison
{
    internal IReadOnlyList<SnapshotFieldChange> Changes { get; }
    internal IReadOnlyList<SnapshotFieldChange> ExpectedChanges =>
        Changes.Where(change => change.Expected).ToArray();
    internal IReadOnlyList<SnapshotFieldChange> UnclassifiedChanges =>
        Changes.Where(change => !change.Expected).ToArray();

    internal SnapshotComparison(IReadOnlyList<SnapshotFieldChange> changes)
    {
        Changes = changes;
    }
}

internal static class CharacterSnapshotComparison
{
    internal static SnapshotComparison Compare(
        SyntheticCharacterSnapshot before, SyntheticCharacterSnapshot after,
        IEnumerable<string> selectedFields, IEnumerable<string> expectedChanges)
    {
        var expected = new HashSet<string>(expectedChanges, StringComparer.Ordinal);
        var changes = new List<SnapshotFieldChange>();
        foreach (var field in selectedFields.Distinct(StringComparer.Ordinal))
        {
            var oldValue = Value(before, field);
            var newValue = Value(after, field);
            if (oldValue != newValue)
                changes.Add(new SnapshotFieldChange(field, oldValue, newValue, expected.Contains(field)));
        }
        return new SnapshotComparison(changes.AsReadOnly());
    }

    private static string Value(SyntheticCharacterSnapshot snapshot, string field)
    {
        return field switch
        {
            "identity" => snapshot.Identity,
            "max-hp" => snapshot.MaxHp.ToString(),
            "current-hp" => snapshot.CurrentHp.ToString(),
            "max-ep" => snapshot.MaxEp.ToString(),
            "current-ep" => snapshot.CurrentEp.ToString(),
            "attributes" => Pairs(snapshot.Attributes),
            "learned-skills" => Pairs(snapshot.LearnedSkills),
            "equipment-modifiers" => Pairs(snapshot.EquipmentModifiers),
            "progression" => Pairs(snapshot.Progression),
            _ when field.StartsWith("attribute:", StringComparison.Ordinal) =>
                Entry(snapshot.Attributes, field["attribute:".Length..]),
            _ => throw new ArgumentException("Unsupported selected field: " + field)
        };
    }

    private static string Entry<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> values, TKey key)
        where TKey : notnull
    {
        return values.TryGetValue(key, out var value) ? value!.ToString()! : "<missing>";
    }

    private static string Pairs<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> values)
        where TKey : notnull
    {
        return string.Join(",", values.OrderBy(pair => pair.Key)
            .Select(pair => pair.Key + "=" + pair.Value));
    }
}
