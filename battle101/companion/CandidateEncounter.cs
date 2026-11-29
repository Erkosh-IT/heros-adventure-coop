namespace HerosAdventureCoop.Battle;

internal static class CandidateEncounter
{
    private static int selected;
    private static int normalMap;
    private static int normalInstance;
    private static int normalTemplate;
    internal static bool Normal => normalMap != 0 && normalInstance != 0 && normalTemplate != 0;
    internal static int Resident(int map) => map switch { 20310 => 20047, 20507 => 20841, _ => 0 };
    internal static void Select(int map,int instanceId)
    {
        if(selected!=0 || instanceId==0 || instanceId!=Resident(map))
            throw new System.InvalidOperationException("Unexpected native duel resident");
        selected=instanceId;
    }
    internal static bool AllowedEnemy(int instanceId,int template) =>
        selected!=0 && instanceId==selected && template==selected;

    internal static bool SelectNatural(int map, int instanceId, int template)
    {
        if (selected != 0 || !NormalEncounterBridge.IsSupportedWild(map, template) ||
            instanceId <= 0) return false;
        normalMap = map;
        normalInstance = instanceId;
        normalTemplate = template;
        return true;
    }

    internal static bool AllowedNormalEnemy(int instanceId, int template) =>
        Normal && instanceId > 0 && NormalEncounterBridge.IsSupportedWild(normalMap, template);

    internal static void Reset()
    {
        selected = normalMap = normalInstance = normalTemplate = 0;
    }
}
