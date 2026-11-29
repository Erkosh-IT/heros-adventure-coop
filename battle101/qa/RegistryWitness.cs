using System.Collections.Generic;
using WuLin;

namespace HerosAdventureCoop.QA;

internal static class RegistryWitness
{
    internal static object Read()
    {
        if(!GameCharacterManager.HasInstance)return null;
        var data=GameCharacterManager.Instance.SaveData;
        if(data?.createdCharacter==null)return null;
        var rows=new List<object>();
        int counter=data.createdInstanceCount;
        for(int id=counter;id>counter-12 && id>0;id--){
            if(!data.createdCharacter.ContainsKey(id))continue;
            var c=data.createdCharacter[id];
            if(c!=null)rows.Add(new {Id=id,Template=c.TempleteUid,Map=c.CurMapId,Name=c.FullName});
        }
        var party=new List<int>();
        if(PlayerTeamManager.HasInstance){
            var team=PlayerTeamManager.Instance;
            int count=team.TeamSize;
            if(count>=0 && count<=64)for(int i=0;i<count;i++){
                var member=team.GetTeamMemberByIndex(i);
                if(member!=null)party.Add(member.InstanceId);
            }
        }
        return new {Counter=counter,BoundFighterPresent=data.createdCharacter.ContainsKey(-1),PartyIds=party,Recent=rows};
    }
}
