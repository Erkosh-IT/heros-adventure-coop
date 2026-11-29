using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WuLin;
using HarmonyLib;
using System.Reflection;
using NativeProps = Il2CppSystem.Collections.Generic.Dictionary<string,Il2CppSystem.Decimal>;

namespace HerosAdventureCoop;

// Called only for a fresh unregistered summon. A successful return is required before battlefield insertion.
internal static class StarterProjection
{
    private const string NpcDifficulty = "难度修正_0";
    private const int NpcDifficultyId = 111;
    [ThreadStatic] private static CreationScope creation;
    private sealed class CreationScope
    {
        internal IntPtr Character;
        internal HashSet<IntPtr> Existing;
        internal int Captures, Suppressed, OtherTargets;
    }
    internal static object LastCleanCreation {get;private set;}
    internal static object LastStamina {get;private set;}

    // Scoped, fixed starter fixture. The external library belongs solely to the temporary fighter.
    // Native AddBuff/SetExternalBuffLib can dispatch shared game events and are unnecessary here.
    internal static bool TryStamina(GameCharacterInstance c, string signed,bool fromLearnedDonor=false)
    {
        LastStamina=null;
        var team=PlayerTeamManager.Instance;
        var owner=team.PlayerDataInstance;
        string hostBefore=GuestCombatDescriptor.For(owner);
        var target=c?.buffLib;
        if(c==null || c.InstanceId!=-1 || target?.ownerCharacter?.Pointer!=c.Pointer ||
            team.HasCharacterAsMember(c,false) || GameCharacterManager.Instance.SaveData.createdCharacter.ContainsKey(-1) ||
            target.Pointer==owner.buffLib.Pointer || (target.externalBuffLibs?.Count??0)!=0 || CountNpcDifficulty(c)!=0 ||
            !GuestStarterLoadout.TryParse(signed,out var s) || !s.Stamina || string.IsNullOrEmpty(hostBefore) ||
            (fromLearnedDonor ? !LearnedDonor.AuthenticatesFoundation(signed) : GuestStarterLoadout.For(owner)!=signed) ||
            !GuestStarterLoadout.TryParse(GuestStarterLoadout.For(c),out var actual) || actual.Stamina ||
            !s.Values.SequenceEqual(actual.Values) || !s.Traits.SequenceEqual(actual.Traits) ||
            s.Force!=actual.Force || s.Hp!=actual.Hp || s.Ep!=actual.Ep ||
            new[]{0,1,2,5}.Any(i=>s.Effective[i]!=actual.Effective[i]))return false;
        foreach(var k in GuestStarterLoadout.StaminaKeys)
            if(GuestStarterLoadout.Exact(target.GetState(k,true,true))!=0m)return false;
        var data=BaseDataClass.GetGameData<GameData.BuffDataScriptObject>()?.GetData(GuestStarterLoadout.StaminaUid);
        if(!GuestStarterLoadout.IsStaminaAsset(data))return false;
        var lib=new BuffLib();
        var ext=new Il2CppSystem.Collections.Generic.List<BuffLib>();
        var item=new BuffInstance(data,null,new Il2CppSystem.Decimal(1));
        if(!item.IsValid || item.Templete?.Uid!=GuestStarterLoadout.StaminaUid || lib.buffInstances==null ||
            lib.buffInstances.Count!=0 || lib.buffStats==null || lib.buffStats.Count!=0 || lib.ownerCharacter!=null ||
            lib.Pointer==target.Pointer || lib.Pointer==team.TeamBuffLib?.Pointer || lib.Pointer==team.TeamLeaderBuffLib?.Pointer)return false;
        item.m_CachedLib=lib;
        lib.buffInstances.Add(item);
        for(int i=0;i<GuestStarterLoadout.StaminaKeys.Length;i++)
        {
            var value=item.GetContinousEffectValue(i);
            if(GuestStarterLoadout.Exact(value)!=-.2m)return false;
            lib.buffStats.Add(GuestStarterLoadout.StaminaKeys[i],value);
        }
        ext.Add(lib);
        target._externalBuffLibs_k__BackingField=ext;
        var result=GuestStarterLoadout.For(c);
        bool original=GuestCombatDescriptor.For(owner)==hostBefore &&
            (fromLearnedDonor ? LearnedDonor.AuthenticatesFoundation(signed) : GuestStarterLoadout.For(owner)==signed);
        LastStamina=new { NativeUid=item.Templete.Uid, Source=item.dataId, InstanceStack=GuestStarterLoadout.Exact(item.stack),
            Effects=GuestStarterLoadout.StaminaKeys.Select(k=>GuestStarterLoadout.Exact(target.GetState(k,true,true))).ToArray(),
            Native=GuestStarterLoadout.HasStaminaContext(c), Original=original, Matched=result==signed };
        return original && result==signed;
    }

    private static void IdentifyNew(GameCharacterInstance __instance, GameData.CharacterPoolData __0, int __1)
    {
        var s=creation;
        if(s==null || __1!=-1 || __0?.Uid!=GuestStarterLoadout.Template) return;
        s.Captures++;
        if(s.Captures==1 && __instance!=null && !s.Existing.Contains(__instance.Pointer))
            s.Character=__instance.Pointer;
    }

    private static bool PermitApplication(GameCharacterInstance __instance,string __0, CharacterBuffSource __1,int __2,
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Il2CppSystem.Decimal> __3)
    {
        var s=creation;
        if(s==null || __0!=NpcDifficulty) return true;
        if (__instance==null || s.Character==IntPtr.Zero || __instance.Pointer!=s.Character)
        {
            s.OtherTargets++;
            return true;
        }
        if(s.Captures!=1 || s.Suppressed!=0 || __1!=CharacterBuffSource.Default || __2!=1 ||
            (__3!=null && __3.Length!=0) || __instance.InstanceId!=-1) return true;
        s.Suppressed++;
        return false;
    }

    private static int CountNpcDifficulty(GameCharacterInstance c)
    {
        var lib=c?.buffLib;
        if(lib==null || lib.ownerCharacter?.Pointer!=c.Pointer || lib.buffInstances==null) return -1;
        int count=0;
        for(int i=0;i<lib.buffInstances.Count;i++)
        {
            var buff=lib.buffInstances[i];
            if(buff!=null && buff.IsValid && buff.Templete?.Uid==NpcDifficultyId && buff.Templete.UName==NpcDifficulty)count++;
        }
        return count;
    }

    internal static GameCharacterInstance CleanCandidate(GameCharacterInstance baseline,string authenticated,bool fromLearnedDonor=false)
    {
        LastCleanCreation=null;
        string found=GuestStarterLoadout.For(baseline);
        if(!GuestStarterLoadout.TryParse(found,out var observed) || !GuestStarterLoadout.TryParse(authenticated,out var desired) ||
            found==authenticated || observed.Ep!=desired.Ep || observed.Hp*2!=desired.Hp ||
            observed.Effective[2]*2!=desired.Effective[2] || observed.Effective[0]*2!=desired.Effective[0] ||
            !observed.Values.SequenceEqual(desired.Values) || !observed.Traits.SequenceEqual(desired.Traits) ||
            observed.Force!=desired.Force || baseline.InstanceId!=-1 || creation!=null) return null;
        var chars=GameCharacterManager.Instance;
        var team=PlayerTeamManager.Instance;
        var local=team.PlayerDataInstance;
        string ownerBefore=GuestCombatDescriptor.For(local);
        var diff=GameManager.gameDiffData;
        int beforeCount=CountNpcDifficulty(baseline), hostBefore=CountNpcDifficulty(local);
        LastCleanCreation=new {Stage="inspected",Difficulty=diff?.Uid,Asset=diff?.DiffModifyBuff,BuffId=NpcDifficultyId,
            BaselineCount=beforeCount,HostCount=hostBefore,Before=found};
        if(diff==null || diff.Uid!=0 || diff.DiffModifyBuff!=NpcDifficulty || beforeCount!=1 || hostBefore!=0 ||
            string.IsNullOrEmpty(ownerBefore) || (fromLearnedDonor ? !LearnedDonor.AuthenticatesFoundation(authenticated) :
            GuestStarterLoadout.For(local)!=authenticated) || chars.SaveData.createdCharacter.ContainsKey(-1) ||
            team.HasCharacterAsMember(baseline,false))return null;
        var data=BaseDataClass.GetGameData<GameData.BuffDataScriptObject>()?.GetData(NpcDifficultyId);
        var marks=data?.ContinousEffect;
        var expected=new HashSet<string>(new[]{"攻击%","防御%","生命%","轻功%"},StringComparer.Ordinal);
        if(data==null || data.UName!=NpcDifficulty || marks==null || marks.Length!=4 ||
            (data.InstantEffect?.Length??0)!=0 || (data.EndRemoveEffect?.Length??0)!=0 ||
            data.ClearTags==null || data.ClearTags.Length!=1 || data.ClearTags[0]!="加入队伍")return null;
        for(int i=0;i<marks.Length;i++)
        {
            var e=marks[i];
            if(e==null || !expected.Remove(e.key) || e.dValues==null || e.dValues.Count!=1 || (double)e.dValues[0]!=-0.5)return null;
        }
        var all=new HashSet<IntPtr>{local.Pointer,baseline.Pointer};
        foreach(var kv in chars.SaveData.createdCharacter) if(kv.Value!=null)all.Add(kv.Value.Pointer);
        var s=new CreationScope{Existing=all};
        string id="local.herosadventure.coop.trial.factory."+Guid.NewGuid().ToString("N");
        var h=new Harmony(id);
        var type=typeof(GameCharacterInstance);
        MethodInfo apply=AccessTools.DeclaredMethod(type,"ApplyBuff",new[]{typeof(string),typeof(CharacterBuffSource),typeof(int),
            typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Il2CppSystem.Decimal>)});
        var init=AccessTools.DeclaredMethod(type,"InitCharacter",new[]{typeof(GameData.CharacterPoolData),typeof(int),typeof(GameData.FactionJobData),typeof(int)});
        if(init==null || apply==null) return null;
        int registry=chars.SaveData.createdCharacter.Count,counter=chars.SaveData.createdInstanceCount,party=team.TeamSize;
        GameCharacterInstance result;
        try
        {
            h.Patch(init,prefix:new HarmonyMethod(typeof(StarterProjection),nameof(IdentifyNew)));
            h.Patch(apply,prefix:new HarmonyMethod(typeof(StarterProjection),nameof(PermitApplication)));
            creation=s;
            result=chars.CreateCharacter(GuestStarterLoadout.Template,-1,false,-1,-1);
        }
        finally {creation=null;h.UnpatchSelf();}
        int afterCount=CountNpcDifficulty(result);
        LastCleanCreation=new {Stage="factory-return",Difficulty=diff.Uid,Asset=diff.DiffModifyBuff,BuffId=NpcDifficultyId,
            BaselineCount=beforeCount,HostCountBefore=hostBefore,HostCountAfter=CountNpcDifficulty(local),NewCount=afterCount,
            s.Captures,s.Suppressed,s.OtherTargets,ExactPointer=result!=null && s.Character==result.Pointer,Before=found,
            RegistryBefore=registry, RegistryAfter=chars.SaveData.createdCharacter.Count,PartyBefore=party,PartyAfter=team.TeamSize};
        if(s.Captures!=1 || s.Suppressed!=1 || s.OtherTargets!=0 || result==null || result.Pointer!=s.Character ||
            result.InstanceId!=-1 || all.Contains(result.Pointer) || afterCount!=0 || CountNpcDifficulty(local)!=hostBefore || GuestCombatDescriptor.For(local)!=ownerBefore ||
            CountNpcDifficulty(baseline)!=beforeCount || chars.SaveData.createdCharacter.Count!=registry ||
            chars.SaveData.createdInstanceCount!=counter || chars.SaveData.createdCharacter.ContainsKey(-1) || team.TeamSize!=party)
            throw new InvalidDataException("Clean temporary creation did not isolate exactly one native difficulty application");
        return result;
    }
    private static Il2CppSystem.Decimal NativeFixed(int raw)
    {
        decimal n = raw / 10000m;
        int[] bits = decimal.GetBits(n);
        return new Il2CppSystem.Decimal(bits[0],bits[1],bits[2],bits[3]<0,(byte)((bits[3]>>16)&255));
    }

    // The game's aggregate getter may produce an empty cache for a detached
    // non-party instance. Evaluate only the three flat martial bonuses for
    // which this encounter supports both the skill assets and the rank.
    private static NativeProps RankedModifiers(GameCharacterInstance owner,
        Il2CppSystem.Collections.Generic.List<KungfuInstance> skills)
    {
        var totals=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<skills.Count;i++)
        {
            var skill=skills[i];
            if(!LearnedDonor.IsOwned(owner,skill,skill.TempleteUid))
                throw new InvalidDataException("Unowned native martial skill during projection");
            var rows=skill.LevelTemplete.CharacterPropAdd;
            if(rows==null || rows.Length!=3)
                throw new InvalidDataException("Unsupported martial bonus count");
            var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var row in rows)
            {
                if(row==null || row.key is not ("拳掌" or "攻击" or "武学常识") || !keys.Add(row.key))
                    throw new InvalidDataException("Unsupported martial bonus key");
                var decimals=row.dValues;
                var integers=row.values;
                int dc=decimals?.Count??0, ic=integers?.Count??0;
                if(dc>1 || ic>1 || dc+ic==0)
                    throw new InvalidDataException("Unsupported martial bonus shape");
                decimal value=dc==1 ? GuestStarterLoadout.Exact(decimals[0]) : integers[0];
                if(value<=0 || value>1000 || value!=decimal.Truncate(value) || ic==1 && integers[0]!=value)
                    throw new InvalidDataException("Unsupported martial bonus value");
                totals.TryGetValue(row.key,out int old);
                totals[row.key]=checked(old+(int)value*10000);
            }
        }
        var result=new NativeProps();
        foreach(var kv in totals)result.Add(kv.Key,NativeFixed(kv.Value));
        return result;
    }

    internal static bool TryPrepare(GameCharacterInstance target, string loadout, bool learned = false)
    {
        if (!GuestStarterLoadout.TryParse(loadout,out var donor) || target == null || target.InstanceId != -1 ||
            target.TempleteUid != GuestStarterLoadout.Template || target.Level != 1 || target.Avatar != "100")
            throw new InvalidDataException("A valid starter and a fresh native temporary object are required");
        var registry = GameCharacterManager.Instance.SaveData.createdCharacter;
        var team = PlayerTeamManager.Instance;
        if (registry.ContainsKey(-1) || team.PlayerDataInstance.Pointer == target.Pointer ||
            team.HasCharacterAsMember(target, false)) throw new InvalidDataException("Target is already persistent");
        // Trait 1's entire starter effect is the skill and weapon below. Check the loaded
        // definition before accepting this sole difference; never dispatch SetTraits.
        var existingTraits = new List<int>();
        if (target.Traits != null)
            for (int i=0;i<target.Traits.Count;i++) existingTraits.Add(target.Traits[i]);
        bool addBackground=!existingTraits.OrderBy(x=>x).SequenceEqual(donor.Traits);
        if (addBackground)
        {
            if (existingTraits.Count!=0 || donor.Traits.Count!=1 || donor.Traits[0]!=1) return false;
            var trait=BaseDataClass.GetGameData<GameData.TraitDataScriptObject>()?.GetData(1);
            var skillTemplate=BaseDataClass.GetGameData<GameData.KungfuDataScriptObject>()?.GetData(40201);
            var weaponTemplate=BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(10001);
            if (trait==null || skillTemplate==null || weaponTemplate==null || trait.UName!="DefaultBgTrait_0" ||
                trait.BonusKungfu!=skillTemplate.UName || trait.DefaultWeapon!=weaponTemplate.UName ||
                !string.IsNullOrEmpty(trait.BonusBuff) || trait.BonusCoin!=0 || (trait.BonusItem?.Length??0)!=0 ||
                (trait.CharacterRelationModifies?.Length??0)!=0 || (trait.FactionFameModifies?.Length??0)!=0) return false;
        }
        if (target.ActivedInternalKungfuId != -1 || target.ActivedUniqueKungfuId != 0) return false;

        var bm = BattleManager.instance;
        if (!bm && BattleManager.HasInstance) bm=BattleManager.Instance;
        var actors=bm.GetAllBattleActors(true);
        var owners=new List<GameCharacterInstance>{team.PlayerDataInstance};
        for(int i=0;i<actors.Count;i++)owners.Add(actors[i].info.characterInstance);
        if (owners.Any(c=>c==null || c.Pointer==target.Pointer)) throw new InvalidDataException("Temporary character aliases a native participant");
        var owned = new HashSet<IntPtr>();
        foreach(var c in owners)
        {
            if(c.Traits!=null)owned.Add(c.Traits.Pointer);
            if(c.kungfuInstances!=null)
            {
                owned.Add(c.kungfuInstances.Pointer);
                for(int i=0;i<c.kungfuInstances.Count;i++) if(c.kungfuInstances[i]!=null)owned.Add(c.kungfuInstances[i].Pointer);
            }
            if(c.equipSlot!=null)
            {
                owned.Add(c.equipSlot.Pointer);
                foreach(var kv in c.equipSlot)if(kv.Value!=null)owned.Add(kv.Value.Pointer);
            }
            if(c.m_TeamMemberState!=null)owned.Add(c.m_TeamMemberState.Pointer);
            foreach(var map in new[]{c.m_originProps,c.m_additionProps,c.m_kungfuModifiedProps,c.m_equipModifiedProps})
                if(map!=null)owned.Add(map.Pointer);
        }
        void NewObject(IntPtr pointer)
        {
            if (pointer==IntPtr.Zero || !owned.Add(pointer)) throw new InvalidDataException("Aliased mutable projection object");
        }
        NativeProps Map(int group,NativeProps source)
        {
            var map=new NativeProps();
            NewObject(map.Pointer);
            // Preserve template-owned default non-combat values. Ignore all personal progression from the peer.
            if(source!=null)foreach(var kv in source)
                if(Array.IndexOf(GuestStarterLoadout.Keys,kv.Key)<0)map.Add(kv.Key,kv.Value);
            foreach(var v in donor.Values)
                if(v.Key/32==group)map.Add(GuestStarterLoadout.Keys[v.Key%32],NativeFixed(v.Value));
            return map;
        }
        var skills=new Il2CppSystem.Collections.Generic.List<KungfuInstance>();
        NewObject(skills.Pointer);
        var skill=new KungfuInstance(40201,1);
        NewObject(skill.Pointer);
        // Native constructor only initializes identifiers. InitKungFu resolves the asset and owner.
        // Its team-member UI registration is conditional on being a native party member; this target cannot be one.
        skill.InitKungFu(target);
        if(skill.TempleteUid!=40201 || skill.Level!=1 || skill.Templete==null || skill.LevelTemplete==null ||
            skill.GameCharacterInstance?.Pointer!=target.Pointer) throw new InvalidDataException("Unresolved private skill");
        skills.Add(skill);
        if(learned)
        {
            int rank=LearnedDonor.AuthenticatedRank;
            if(!LearnedDonor.Supports(LearnedDonor.SkillId,rank))return false;
            var extra=new KungfuInstance(LearnedDonor.SkillId,rank);
            NewObject(extra.Pointer);
            extra.InitKungFu(target);
            if(!LearnedDonor.IsOwned(target,extra) || extra.Level!=rank) throw new InvalidDataException("Unresolved private learned skill");
            skills.Add(extra);
        }
        var gear=new Il2CppSystem.Collections.Generic.Dictionary<ItemType,GameItemInstance>();
        NewObject(gear.Pointer);
        foreach(var item in new[]{(slot:4063,id:10001),(slot:4096,id:12005)})
        {
            var copy=new GameItemInstance(item.id,1,-1);
            NewObject(copy.Pointer);
            if(!copy.IsValid || copy.TempleteId!=item.id)throw new InvalidDataException("Unresolved private equipment");
            copy._cachedEquipingCharacter_k__BackingField=target;
            gear.Add((ItemType)item.slot,copy);
        }
        var member=new TeamMemberState{isJoined=false,curHp=donor.Hp,curEp=donor.Ep};
        NewObject(member.Pointer);
        if (addBackground)
        {
            var traits=new Il2CppSystem.Collections.Generic.List<int>();
            NewObject(traits.Pointer);
            traits.Add(1);
            target._Traits_k__BackingField=traits;
        }
        target.m_interForceType=(InterForceType)donor.Force;
        target.kungfuInstances=skills;
        target.equipSlot=gear;
        target.m_originProps=Map(0,target.m_originProps);
        target.m_additionProps=Map(1,target.m_additionProps);
        target.m_kungfuModifiedProps=learned ? RankedModifiers(target,skills) : Map(2,target.m_kungfuModifiedProps);
        target.m_equipModifiedProps=Map(3,target.m_equipModifiedProps);
        target.m_TeamMemberState=member;
        // These two caches were populated explicitly with the signed native contribution maps.
        target.m_EquipPropDirty=false;
        target.m_KungfuPropDirty=false;
        return string.Equals(GuestStarterLoadout.For(target,learned),loadout,StringComparison.Ordinal);
    }
}
