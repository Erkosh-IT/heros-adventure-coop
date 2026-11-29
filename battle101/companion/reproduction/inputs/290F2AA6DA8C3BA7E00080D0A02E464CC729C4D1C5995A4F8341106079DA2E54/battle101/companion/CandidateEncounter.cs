namespace HerosAdventureCoop.Battle;

internal static class CandidateEncounter
{
    private static int selected;
    internal static int Resident(int map) => map switch { 20310 => 20047, 20507 => 20841, 2250 => 20741, _ => 0 };
    // Read only. Battle dispatch still uses native per-activation movement cells and skill range.
    internal static int ApproachLength(WuLin.MapManager map,UnityEngine.Vector3Int start,UnityEngine.Vector3Int foe)
    {
        if(start.z!=foe.z) return -1;
        var dirs=new[]{UnityEngine.Vector3Int.left,UnityEngine.Vector3Int.right,UnityEngine.Vector3Int.down,UnityEngine.Vector3Int.up};
        var seen=new System.Collections.Generic.HashSet<UnityEngine.Vector3Int>{start};
        var pending=new System.Collections.Generic.Queue<(UnityEngine.Vector3Int cell,int cost)>();
        pending.Enqueue((start,0));
        while(pending.Count>0 && seen.Count<=2048)
        {
            var (cell,cost)=pending.Dequeue();
            foreach(var dir in dirs)
            {
                var next=cell+dir;
                if(next==foe)return cost;
                if(cost<45 && seen.Add(next) && !map.IsBlock(next) && !map.IsSwimGrid(next))
                    pending.Enqueue((next,cost+1));
            }
        }
        return -1;
    }
    internal static void Select(int map,int instanceId)
    {
        if(selected!=0 || instanceId==0 || instanceId!=Resident(map))
            throw new System.InvalidOperationException("Unexpected native duel resident");
        selected=instanceId;
    }
    internal static bool AllowedEnemy(int instanceId,int template) =>
        selected!=0 && instanceId==selected && template==selected;
}
