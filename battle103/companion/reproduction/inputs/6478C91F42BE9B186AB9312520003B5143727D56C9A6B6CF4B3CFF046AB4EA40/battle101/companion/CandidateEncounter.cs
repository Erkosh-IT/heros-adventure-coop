namespace HerosAdventureCoop.Battle;

internal static class CandidateEncounter
{
    private static int selected;
    internal static int Resident(int map) => map switch { 20310 => 20047, 20507 => 20841, _ => 0 };
    internal static void Select(int map,int instanceId)
    {
        if(selected!=0 || instanceId==0 || instanceId!=Resident(map))
            throw new System.InvalidOperationException("Unexpected native duel resident");
        selected=instanceId;
    }
    internal static bool AllowedEnemy(int instanceId,int template) =>
        selected!=0 && instanceId==selected && template==selected;
}
