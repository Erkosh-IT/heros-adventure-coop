using System.Collections.Generic;
using WuLin;

namespace HerosAdventureCoop.QA;

// Read-only inventory witness for the disposable guest QA observer. No writes or input.
internal static class BattleBagRead
{
    internal static object Snapshot()
    {
        if(!PlayerTeamManager.HasInstance)return null;
        var team=PlayerTeamManager.Instance;
        var pack=team.TeamInventory;
        var state=team.dataContainer?.initedObject;
        if(pack==null || state?.playerTeamInventory?.Pointer!=pack.Pointer || pack.Contents==null || pack.Contents.Count>256)return null;
        var rows=new List<object>();
        for(int i=0;i<pack.Contents.Count;i++){
            var row=pack.Contents[i];
            if(row==null || !row.IsValid)return null;
            rows.Add(new {Id=row.TempleteId,Count=row.Stack,EquippedBy=row.cachedEquipingCharacter?.InstanceId});
        }
        return new {Members=rows.Count,Rows=rows};
    }
}
