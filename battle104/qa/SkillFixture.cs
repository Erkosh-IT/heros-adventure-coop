using System;
using System.Linq;
using System.IO;
using WuLin;

namespace HerosAdventureCoop.QA;

internal static class SkillFixture
{
    const int Skill=40202;
    static bool invoked;
    static decimal Exact(Il2CppSystem.Decimal d){
        var b=Il2CppSystem.Decimal.GetBits(d);
        return new decimal(new[]{b[0],b[1],b[2],b[3]});
    }
    static decimal[] Numbers(Il2CppSystem.Collections.Generic.List<Il2CppSystem.Decimal> values){if(values==null)return null;var a=new decimal[values.Count]; for(int i=0;i<a.Length;i++)a[i]=Exact(values[i]);return a;}
    static object Asset(int id){
        var d=BaseDataClass.GetGameData<GameData.BuffDataScriptObject>()?.GetData(id);
        if(d==null)return null;
        return new {d.Uid,d.UName,d.CouldDuplicate,TickType=d.TickType.ToString(),
            Continuous=d.ContinousEffect?.Select(e=>new {e.key,Values=Numbers(e.dValues)}).ToArray(),
            Instant=d.InstantEffect?.Select(e=>new {e.key,Values=Numbers(e.dValues)}).ToArray(),
            End=d.EndRemoveEffect?.Select(e=>new {e.key,Values=Numbers(e.dValues)}).ToArray(),
            DynamicCount=d.DynamicModifier?.Length??0,AuraCount=d.BattleAruas?.Length??0,
            Teammates=d.TeammateBuff?.Count??0,TeamNames=d.TeammateBuff?.refNames?.Count??0,TeamCached=d.TeammateBuff?.cachedData?.Count??0};
    }
    static object Libraries(GameCharacterInstance c){
        var result=new System.Collections.Generic.List<object>();
        string[] keys={"额外伤害系数","防御%","轻功%"};
        var lib=c.buffLib;
        if(lib?.externalBuffLibs!=null)foreach(var ext in lib.externalBuffLibs){
            if(ext?.buffInstances==null)continue;
            var effects=new System.Collections.Generic.List<object>();
            foreach(var buff in ext.buffInstances){
                if(buff==null || !buff.IsValid || buff.Templete==null)continue;
                var d=buff.Templete;
                effects.Add(new {d.Uid,buff.dataId,Values=Enumerable.Range(0,d.ContinousEffect?.Length??0)
                    .Select(i=>Exact(buff.GetContinousEffectValue(i))).ToArray()});
            }
            result.Add(new {Effects=effects,Values=keys.Select(k=>Exact(ext.GetState(k,false,true))).ToArray()});
        }
        return new {Assets=new[]{18,19,23,24}.Select(Asset).ToArray(),Libraries=result,Keys=keys,
            Own=keys.Select(k=>Exact(lib.GetState(k,false,true))).ToArray(),Full=keys.Select(k=>Exact(lib.GetState(k,true,true))).ToArray()};
    }
    static object Row(KungfuInstance k){
        var level=k.LevelTemplete;
        var props=new System.Collections.Generic.List<object>();
        var entries=level?.CharacterPropAdd;
        if(entries!=null)foreach(var entry in entries){
            if(entry==null){props.Add(null);continue;}
            var integers=new System.Collections.Generic.List<int>();
            var decimals=new System.Collections.Generic.List<decimal>();
            if(entry.values!=null)foreach(var v in entry.values)integers.Add(v);
            if(entry.dValues!=null)foreach(var v in entry.dValues){
                var bits=Il2CppSystem.Decimal.GetBits(v);
                decimals.Add(new decimal(new[]{bits[0],bits[1],bits[2],bits[3]}));
            }
            props.Add(new {entry.key,Integers=entry.values==null?null:integers,
                Decimals=entry.dValues==null?null:decimals,NativeValue=k.GetCharacterPropAdd(entry.key).ToString()});
        }
        return new {Id=k.TempleteUid,k.Level,Instance=k.Pointer.ToInt64(),Owner=k.GameCharacterInstance?.Pointer.ToInt64(),
            EpCost=k.GetRealEpCost(),LevelTemplate=level?.Uid,LevelName=level?.UName,HasCharacterPropAdd=entries!=null,CharacterPropAdd=props};
    }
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
            MaxHP=effective[0],MaxEP=effective[1],Effective=effective,Gear=gear,GearModifiers=mods,Skills=rows,External=Libraries(c),Invoked=invoked};
    }
    internal static void Learn(string role){
        if(role!="Join" || Environment.UserName!="HeroJoin" || !File.Exists(@"C:\HeroSmoke\learn104-fixture.flag") || invoked ||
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
        var gained=c.InstantLearnKungfu(Skill,2,true);
        if(gained==null || gained.TempleteUid!=Skill || gained.Level!=2 || c.KungfuInstances.Count!=2 ||
           c.KungfuInstances[1].Pointer!=gained.Pointer)throw new InvalidOperationException("Native learning readback mismatch");
    }
}
