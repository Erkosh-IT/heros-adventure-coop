using System;
using System.Collections.Generic;
using System.Globalization;

namespace HerosAdventureCoop;

// Stable saved identity = map ID and building SaveID. The remaining fields
// validate the authored object and reward before its native action may run.
internal sealed record CollectibleDefinition(int Map, int Building, string Name,
    int X, int Y, int Z, int Item, int Quantity)
{
    internal int Reach => 2;
    internal string Key => FormattableString.Invariant($"{Map}/{Building}");
}

internal static class Catalog
{
    internal static IReadOnlyList<CollectibleDefinition> All { get; } = Array.AsReadOnly(new[]
    {
        new CollectibleDefinition(1301, 11, "xianglu1_2_2", 2, 2, 0, 23204, 2),
        new CollectibleDefinition(1400, 6, "guanmu2_34_5", 34, 5, 0, 27103, 1)
    });
}
