using System;
using System.Linq;
using System.IO;
using WuLin;

namespace HerosAdventureCoop.QA;

internal static class SkillFixture
{
    const int Skill=40202;
    static bool invoked;
    static object Row(KungfuInstance k)=>new {Id=k.TempleteUid, k.Level, Instance=k.Pointer.ToInt64(), Owner=k.GameCharacterInstance?.Pointer.ToInt64(), EpCost=k.GetRealEpCost()};
    internal static object Read(){
        if(!PlayerTeamManager.HasInstance)return null;
        var c=PlayerTeamManager.Instance.PlayerDataInstance;
        if(c?.KungfuInstances==null)return null;
        var rows=new System.Collections.Generic.List<object>();
        foreach(var k in c.KungfuInstances) if(k!=null)rows.Add(Row(k));
        return new {c.InstanceId,c.TempleteUid,NativeCharacter=c.Pointer.ToInt64(),c.Level,c.CurEp,Skills=rows,Invoked=invoked};
    }
    internal static void Learn(string role){
        if(role!="Join" || Environment.UserName!="HeroJoin" || !File.Exists(@"C:\HeroSmoke\learn102-fixture.flag") || invoked ||
           !RoamingManager.IsRoamingMode || !RoamingManager.PlayerIsControlable || RoamingManager.IsInStory ||
           MapManager.Instance.GetCurMapID()!=1301)
            throw new InvalidOperationException("Disposable native Join temple fixture required");
        var c=PlayerTeamManager.Instance.PlayerDataInstance;
        var old=c.KungfuInstances;
        if(!c.IsMainCharacter || c.InstanceId!=100401 || old.Count!=1 || old[0].TempleteUid!=40201 || old[0].Level!=1)
            throw new InvalidOperationException("Unexpected donor or pre-existing skill state");
        const string name="\u7f57\u6c49\u62f3\u6cd5";
        var eligible=c.CouldLearnKungfu(name,true);
        if(eligible!=GameCharacterInstance.EquipingCheckResult.Ok)throw new InvalidOperationException("Native prerequisites: "+eligible);
        invoked=true;
        var gained=c.InstantLearnKungfu(Skill,1,true);
        if(gained==null || gained.TempleteUid!=Skill || gained.Level!=1 || c.KungfuInstances.Count!=2 ||
           c.KungfuInstances[1].Pointer!=gained.Pointer)throw new InvalidOperationException("Native learning readback mismatch");
    }
}
