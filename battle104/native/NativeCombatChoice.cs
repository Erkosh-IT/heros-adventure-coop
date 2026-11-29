using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.QA;

// The stock mouse handler in BattleControl.Update commits a highlighted destination
// through MoveActiveActorTo(cell,null). Its targeting branch constructs regular
// Kungfu cast data with the learned skill and absolute cursor cell.
internal static class NativeCombatChoice
{
    private const int StarterSkill = 40201;
    private static BattleManager Manager => BattleManager.instance ? BattleManager.instance : BattleManager.HasInstance ? BattleManager.Instance : null;
    private static bool Ready(BattleActor a)
    {
        var m=Manager;
        var c=BattleControl.instance;
        if (!m || !c || a==null || a.info?.characterInstance==null || a.battleTeam!=BattleTeamEnum.Player ||
            !a.IsAlive || !a.IsInBattle || a.isAI || m.isBattleFinished || m.ActorInAction?.Pointer!=a.Pointer ||
            m.ActiveActorStateMachineData?.actor?.Pointer!=a.Pointer || m.IsAdditionAction() ||
            c.IsAutoBattle || c.m_HasUndealtAutoBattle || c.isDebuggingControl || c.m_IsNormalAttackAssisting ||
            !c.CouldInteractive()) return false;
        return c.actorControlState is BattleControl.ActorControlState.Moving or BattleControl.ActorControlState.BehaviourSelecting;
    }

    private static bool WildGuest(BattleActor a) =>
        HerosAdventureCoop.Battle.CandidateEncounter.Normal && a?.info?.characterInstance?.InstanceId == -1;

    private static bool IsBasicAttackSkill(BattleActor a, KungfuInstance skill)
    {
        if (a == null || skill == null || skill.TempleteUid <= 0) return false;
        try
        {
            if (skill.Templete != null && skill.Templete.IsBasicAttack) return true;
        }
        catch { }
        try
        {
            var basics = a.GetAllBasicAttacks();
            if (basics != null && basics.Count <= 16)
            {
                for (int i = 0; i < basics.Count; i++)
                    if (basics[i] != null && (basics[i].Pointer == skill.Pointer || basics[i].TempleteUid == skill.TempleteUid))
                        return true;
            }
        }
        catch { }
        return false;
    }

    internal static bool AllowsSelection(BattleActor a, KungfuInstance skill)
    {
        if(a?.info?.characterInstance==null || skill==null) return false;
        if(WildGuest(a))
        {
            // v34: Basic / Normal Attacks (IsBasicAttack, 0 EP) may have Level==0 or null GameCharacterInstance
            // when constructed by BattleActor.GetAllBasicAttacks() or KungfuDataScriptObject.allBasicAttack.
            // Check basic-attack status BEFORE Level<1 and KungfuInstances membership.
            if(IsBasicAttackSkill(a, skill)) return true;
            if(skill.TempleteUid<=0 || skill.Level<1) return false;
            if(skill.GameCharacterInstance?.Pointer!=a.info.characterInstance.Pointer || a.info.characterInstance.KungfuInstances==null)
                return false;
        }
        else
        {
            if(skill.GameCharacterInstance?.Pointer!=a.info.characterInstance.Pointer || a.info.characterInstance.KungfuInstances==null)
                return false;
            if(!LearnedDonor.Supports(skill.TempleteUid,skill.Level) ||
               (skill.TempleteUid==LearnedDonor.SkillId && skill.Level!=LearnedDonor.AuthenticatedRank) ||
               (skill.TempleteUid!=StarterSkill && (skill.TempleteUid!=LearnedDonor.SkillId || a.info.characterInstance.InstanceId!=-1)))
                return false;
        }
        var learned=a.info.characterInstance.KungfuInstances;
        if(learned==null || learned.Count>64) return false;
        for(int i=0;i<learned.Count;i++) if(learned[i]?.Pointer==skill.Pointer) return true;
        return false;
    }

    private static bool IsUsableSkill(BattleActor a, KungfuInstance skill)
    {
        if (a == null || skill == null || !AllowsSelection(a, skill)) return false;
        try
        {
            if (!a.IsKungfuAvalible(skill) || a.IsKungfuNeedRemoveWeaponToCast(skill)) return false;
            int cost = skill.GetRealEpCost();
            return cost >= 0 && cost <= a.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep);
        }
        catch { return false; }
    }

    private static List<KungfuInstance> CollectWildCandidates(BattleActor a)
    {
        var list = new List<KungfuInstance>();
        var seen = new HashSet<int>();
        void Add(KungfuInstance k)
        {
            if (k != null && k.TempleteUid > 0 && seen.Add(k.TempleteUid))
                list.Add(k);
        }

        bool hasBasic = false;
        // 1. Native BattleActor.GetAllBasicAttacks() first so Basic / Normal Attack is never truncated.
        try
        {
            var basics = a.GetAllBasicAttacks();
            if (basics != null && basics.Count <= 16)
            {
                for (int i = 0; i < basics.Count; i++)
                {
                    var bk = basics[i];
                    if (bk != null && bk.TempleteUid > 0)
                    {
                        Add(bk);
                        hasBasic = true;
                    }
                }
            }
        }
        catch { }

        // 2. Any live Basic Attack button in BattleUI.createdButtons for this actor.
        try
        {
            foreach (var ui in UnityEngine.Object.FindObjectsOfType<BattleUI>())
            {
                if (!ui || !ui.isActiveAndEnabled || ui.createdButtons == null || ui.createdButtons.Count > 64) continue;
                for (int i = 0; i < ui.createdButtons.Count; i++)
                {
                    var btn = ui.createdButtons[i];
                    var k = btn?.m_CachedKungfu;
                    if (btn != null && btn.battleActor?.Pointer == a.Pointer && k != null && IsBasicAttackSkill(a, k))
                    {
                        Add(k);
                        hasBasic = true;
                    }
                }
            }
        }
        catch { }

        // 3. ActiveActorStateMachineData.avalibleKungfuInstances (Basic Attacks first).
        try
        {
            var avail = Manager?.ActiveActorStateMachineData?.avalibleKungfuInstances;
            if (avail != null && avail.Count <= 64)
            {
                for (int i = 0; i < avail.Count; i++)
                {
                    var k = avail[i];
                    if (k != null && IsBasicAttackSkill(a, k))
                    {
                        Add(k);
                        hasBasic = true;
                    }
                }
            }
        }
        catch { }

        // 4. Fallback: if detached actor -1 yielded no Basic Attack above, resolve from KungfuDataScriptObject.allBasicAttack.
        if (!hasBasic)
        {
            try
            {
                var allBasics = BaseDataClass.GetGameData<GameData.KungfuDataScriptObject>()?.allBasicAttack;
                var owner = a.info?.characterInstance;
                if (allBasics != null && owner != null)
                {
                    for (int i = 0; i < allBasics.Count && i < 16; i++)
                    {
                        var kd = allBasics[i];
                        if (kd == null || kd.Uid <= 0 || !kd.IsBasicAttack) continue;
                        var inst = new KungfuInstance(kd.Uid, 1);
                        inst.InitKungFu(owner);
                        if (inst.Templete != null && !a.IsKungfuNeedRemoveWeaponToCast(inst))
                        {
                            Add(inst);
                            hasBasic = true;
                        }
                    }
                }
            }
            catch { }
        }

        // 5. Learned kungfu skills on the actor.
        var learned = a.info?.characterInstance?.KungfuInstances;
        if (learned != null && learned.Count <= 64)
        {
            for (int i = 0; i < learned.Count; i++)
                Add(learned[i]);
        }
        return list;
    }

    private static KungfuInstance ResolveWildSkill(BattleActor a, int skillId, out ActorActionButton button)
    {
        button = SkillButton(a, skillId);
        if (button != null && button.m_CachedKungfu != null)
            return button.m_CachedKungfu;
        var candidates = CollectWildCandidates(a);
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].TempleteUid == skillId && IsUsableSkill(a, candidates[i]))
                return candidates[i];
        }
        return null;
    }

    private static ActorActionButton SkillButton(BattleActor a,int skillId)
    {
        var uis=UnityEngine.Object.FindObjectsOfType<BattleUI>();
        foreach(var ui in uis)
        {
            if(!ui || !ui.isActiveAndEnabled || ui.createdButtons==null || ui.createdButtons.Count>64) continue;
            for(int i=0;i<ui.createdButtons.Count;i++)
            {
                var button=ui.createdButtons[i];
                if(button && button.isActiveAndEnabled && button.gameObject.activeInHierarchy &&
                   button.battleActor?.Pointer==a.Pointer && button.onClick!=null &&
                   button.kungfuAvalibleState==BattleActor.KungfuAvalibleState.OK && button.m_CachedKungfu?.TempleteUid==skillId &&
                   AllowsSelection(a,button.m_CachedKungfu) && a.IsKungfuAvalible(button.m_CachedKungfu) && !a.IsKungfuNeedRemoveWeaponToCast(button.m_CachedKungfu))
                {
                    int cost=button.m_CachedKungfu.GetRealEpCost();
                    if(cost>=0 && cost<=a.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep))return button;
                }
            }
        }
        return null;
    }

    private static bool ValidEnemy(BattleActor a,BattleActor foe)
    {
        var m=Manager;
        return m && foe?.info?.characterInstance!=null && foe.IsAlive && foe.IsInBattle &&
            foe.battleTeam==BattleTeamEnum.Enemy && foe.Pointer!=a.Pointer &&
            m.GetActorOnTile(foe.actorPositionInt)?.Pointer==foe.Pointer;
    }

    private static bool InRange(BattleActor a,BattleActor foe,KungfuInstance skill)
    {
        if(!ValidEnemy(a,foe)) return false;
        var from=a.actorPositionInt;
        var to=foe.actorPositionInt;
        var castArea=skill.GetCastArea(from);
        if(castArea==null || !castArea.Contains(to)) return false;
        var effect=skill.GetEffectArea(from,to-from);
        if(effect==null || !effect.Contains(to)) return false;
        // The starter skill has friendly fire. Never offer a strike through an ally.
        var roster=HerosAdventureCoop.Battle.NativeDefenceWitness.CombatRoster(Manager);
        if(roster==null) return false;
        for(int i=0;i<roster.Count;i++)
        {
            var other=roster[i];
            if(other!=null && other.IsAlive && other.Pointer!=a.Pointer &&
                other.battleTeam==a.battleTeam && effect.Contains(other.actorPositionInt)) return false;
        }
        return true;
    }

    internal static string Attack(BattleActor a,BattleActor foe,int skillId) =>
        !WildGuest(a) && skillId==StarterSkill &&
        !(a.info.characterInstance.InstanceId==-1 && a.info.characterInstance.KungfuInstances?.Count>=2) ?
        FormattableString.Invariant($"attack:{foe.info.characterInstance.InstanceId}") :
        FormattableString.Invariant($"attack:{foe.info.characterInstance.InstanceId}:{skillId}");

    internal static int RequestedSkill(string choice)
    {
        var f=choice?.Split(':');
        if(f==null || f[0]!="attack")return 0;
        if(f.Length==2)return StarterSkill;
        if(f.Length!=3)return 0;
        if(f[2]=="40201")return StarterSkill;
        if(f[2]=="40202")return LearnedDonor.SkillId;
        if(HerosAdventureCoop.Battle.CandidateEncounter.Normal &&
           int.TryParse(f[2],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int id) &&
           id>0 && f[2]==id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            return id;
        return 0;
    }
    private static string Move(Vector3Int cell) => FormattableString.Invariant($"move:{cell.x}:{cell.y}");
    private static int Dist(Vector3Int a,Vector3Int b) => Math.Abs(a.x-b.x)+Math.Abs(a.y-b.y);

    private static List<BattleActor> LiveEnemies(BattleActor a)
    {
        var roster=HerosAdventureCoop.Battle.NativeDefenceWitness.CombatRoster(Manager);
        var enemies=new List<BattleActor>();
        if(roster==null) return enemies;
        for(int i=0;i<roster.Count;i++)
            if(ValidEnemy(a,roster[i])) enemies.Add(roster[i]);
        return enemies;
    }

    internal static string Describe(BattleActor a)
    {
        var m=Manager;
        var c=BattleControl.instance;
        if(!m || !c || a?.info?.characterInstance==null) return "native combat controls / actor unavailable";
        var data=m.ActiveActorStateMachineData;
        var detail=new List<string>{
            $"actor={a.info.characterInstance.InstanceId} cell={a.actorPositionInt} state={c.actorControlState} ready={Ready(a)}",
            $"scheduler={m.ActorInAction?.info?.characterInstance?.InstanceId}/{data?.actor?.info?.characterInstance?.InstanceId} start={data?.startPos} area={data?.area?.Count}",
            $"alive={a.IsAlive} present={a.IsInBattle} ai={a.isAI} interactive={c.CouldInteractive()} auto={c.IsAutoBattle} extra={m.IsAdditionAction()}"
        };
        var foes=LiveEnemies(a);
        foreach(var ui in UnityEngine.Object.FindObjectsOfType<BattleUI>())
        {
            if(!ui || !ui.isActiveAndEnabled || ui.createdButtons==null) continue;
            detail.Add($"buttons={ui.createdButtons.Count}");
            for(int i=0;i<Math.Min(ui.createdButtons.Count,32);i++)
            {
                var b=ui.createdButtons[i]; 
                if(!b || b.m_CachedKungfu==null) continue;
                var k=b.m_CachedKungfu;
                detail.Add($"skill={k.TempleteUid} owner={b.battleActor?.info?.characterInstance?.InstanceId} button={b.isActiveAndEnabled}/{b.gameObject.activeInHierarchy}/{b.kungfuAvalibleState} learned={AllowsSelection(a,k)} usable={a.IsKungfuAvalible(k)} disarm={a.IsKungfuNeedRemoveWeaponToCast(k)}");
                if(!AllowsSelection(a,k)) continue;
                var from=a.actorPositionInt;
                var area=k.GetCastArea(from);
                for(int j=0;j<Math.Min(foes.Count,4);j++)
                {
                    var f=foes[j];
                    var to=f.actorPositionInt;
                    detail.Add($"foe={f.info.characterInstance.InstanceId}@{to} offset={to-from} cast={area?.Contains(to)} effect={k.GetEffectArea(from,to-from)?.Contains(to)} allowed={InRange(a,f,k)}");
                }
            }
        }
        return string.Join(" | ",detail);
    }

    internal static string[] Options(BattleActor a)
    {
        if(!Ready(a)) return Array.Empty<string>();
        var m=Manager;
        var enemies=LiveEnemies(a);
        if(enemies.Count==0) return Array.Empty<string>();
        var result=new List<string>();
        var skillIds=new List<int>();
        if(WildGuest(a))
        {
            // v34: Always evaluate Basic Attacks first (without requiring a pre-created BattleUI button),
            // followed by all usable learned kungfu skills so Basic Attack is ALWAYS offered alongside skills.
            var candidates = CollectWildCandidates(a);
            for (int i = 0; i < candidates.Count; i++)
            {
                var k = candidates[i];
                var btn = SkillButton(a, k.TempleteUid);
                var usableSkill = btn != null ? btn.m_CachedKungfu : (IsUsableSkill(a, k) ? k : null);
                if (usableSkill == null) continue;
                foreach (var foe in enemies)
                    if (InRange(a, foe, usableSkill))
                        result.Add(Attack(a, foe, usableSkill.TempleteUid));
            }
        }
        else
        {
            skillIds.Add(StarterSkill);
            skillIds.Add(LearnedDonor.SkillId);
            foreach(int id in skillIds)
            {
                var btn=SkillButton(a,id);
                if(btn!=null) foreach(var foe in enemies) if(InRange(a,foe,btn.m_CachedKungfu)) result.Add(Attack(a,foe,id));
            }
        }
        var data=m.ActiveActorStateMachineData;
        var area=data.area;
        if(BattleControl.instance.actorControlState!=BattleControl.ActorControlState.Moving ||
           area==null) return result.ToArray();
        var cells=new List<Vector3Int>();
        int scanned=0;
        foreach(var entry in area)
        {
            if(++scanned>4096) break;
            var cell=entry.Key;
            if(cell.z==a.actorPositionInt.z && cell!=a.actorPositionInt && m.GetActorOnTile(cell)==null &&
                !MapManager.Instance.IsBlock(cell)) cells.Add(cell);
        }
        result.AddRange(cells.OrderBy(cell=>enemies.Min(e=>Dist(cell,e.actorPositionInt)))
            .ThenBy(cell=>cell.x).ThenBy(cell=>cell.y).Take(60).Select(Move));
        return result.ToArray();
    }

    internal static bool AllowsCast(BattleActor a,string choice,KungfuActionCastData cast)
    {
        if(a==null || cast==null || cast.battleActorActionType!=BattleActorActionType.Kungfu || cast.itemInstance!=null ||
            !AllowsSelection(a,cast.kungfuInstance) || Manager.ActorInAction?.Pointer!=a.Pointer) return false;
        var foe=Manager.GetActorOnTile(cast.pos);
        return foe?.info?.characterInstance != null && foe.battleTeam==BattleTeamEnum.Enemy && choice==Attack(a,foe,cast.kungfuInstance.TempleteUid);
    }

    internal static void Dispatch(BattleActor a,string choice)
    {
        if(!Options(a).Contains(choice)) throw new InvalidOperationException("Native combat option expired: "+choice);
        var m=Manager;
        var c=BattleControl.instance;
        if(choice.StartsWith("move:",StringComparison.Ordinal))
        {
            foreach(var entry in m.ActiveActorStateMachineData.area)
                if(Move(entry.Key)==choice)
                {
                    var dest=entry.Key;
                    m.MoveActiveActorTo(dest,null);
                    c.ChangeState(BattleControl.ActorControlState.Moving);
                    return;
                }
        }
        else
        {
            var foes=LiveEnemies(a);
            for(int i=0;i<foes.Count;i++)
            {
                var foe=foes[i];
                int id=RequestedSkill(choice);
                if(Attack(a,foe,id)!=choice) continue;
                ActorActionButton button;
                KungfuInstance skill;
                if (WildGuest(a))
                {
                    skill = ResolveWildSkill(a, id, out button);
                    if (skill == null) break;
                    if (button != null)
                        button.OnClick();
                    else
                        c.OnSelectKungfu(skill);
                }
                else
                {
                    button = SkillButton(a, id);
                    if (!button) break;
                    skill = button.m_CachedKungfu;
                    button.OnClick();
                }
                if(!IsBasicAttackSkill(a, skill) &&
                   (c.actorControlState!=BattleControl.ActorControlState.KungfuTageting || c.cachedSelectedKungfu?.Pointer!=skill.Pointer)) break;
                var cast=new KungfuActionCastData {battleActorActionType=BattleActorActionType.Kungfu,kungfuInstance=skill,pos=foe.actorPositionInt};
                if(!InRange(a,foe,skill) || !AllowsCast(a,choice,cast)) break;
                m.CastActionForActiveActor(cast);
                return;
            }
        }
        throw new InvalidOperationException("Native combat selection did not resolve: "+choice);
    }

    private static BattleActor HostActor()
    {
        var a=Manager?.ActorInAction;
        if(!Ready(a) || a.info.characterInstance.Pointer!=PlayerTeamManager.Instance.PlayerDataInstance?.Pointer)
            throw new InvalidOperationException("Expected the native Host protagonist's manual turn");
        return a;
    }
    internal static string[] HostOptions() => Options(HostActor());
    internal static void HostDispatch(string option) => Dispatch(HostActor(),option);
}
