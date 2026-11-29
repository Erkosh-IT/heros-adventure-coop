using UnityEngine;
using WuLin;

namespace HerosAdventureCoop;

internal static class MapProjection
{
    // Call from the roaming update after matching the remote map to the current map.
    internal static bool TryCellWorld(MapManager map, int x, int y, int z, out Vector3 world)
    {
        world = default;
        if (!map) return false;
        world = map.CellToWorld(new Vector3Int(x, y, z), Vector2.zero);
        return float.IsFinite(world.x) && float.IsFinite(world.y) && float.IsFinite(world.z);
    }
}
