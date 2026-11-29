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
        var effective=new[]{"生命","内力","攻击","防御","轻功","拳掌"}
            .Select(k=>c.GetFinalProp(k,GameCharacterInstance.FinalPropSource.All,true)).ToArray();
        var gear=new System.Collections.Generic.SortedDictionary<int,int>();
        if(c.EquipSlot!=null)foreach(var slot in c.EquipSlot)if(slot.Value!=null)gear.Add((int)slot.Key,slot.Value.TempleteId);
        var mods=new System.Collections.Generic.SortedDictionary<string,decimal>(StringComparer.Ordinal);
        if(c.m_equipModifiedProps!=null)foreach(var kv in c.m_equipModifiedProps){
            var n=Il2CppSystem.Decimal.GetBits(kv.Value);
            mods.Add(kv.Key,new decimal(new[]{n[0],n[1],n[2],n[3]})*10000m);
        }
        return new {c.InstanceId,c.TempleteUid,NativeCharacter=c.Pointer.ToInt64(),c.Level,c.CurHp,c.CurEp,
            MaxHP=effective[0],MaxEP=effective[1],Effective=effective,Gear=gear,GearModifiers=mods,Skills=rows,Invoked=invoked};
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
