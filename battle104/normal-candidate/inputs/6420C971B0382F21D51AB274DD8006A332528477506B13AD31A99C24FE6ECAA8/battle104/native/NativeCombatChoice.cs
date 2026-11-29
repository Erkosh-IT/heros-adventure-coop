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

    internal static bool AllowsSelection(BattleActor a, KungfuInstance skill)
    {
        if(a?.info?.characterInstance==null || skill==null || !LearnedDonor.Supports(skill.TempleteUid,skill.Level) ||
           (skill.TempleteUid==LearnedDonor.SkillId && skill.Level!=LearnedDonor.AuthenticatedRank) ||
           skill.GameCharacterInstance?.Pointer!=a.info.characterInstance.Pointer ||
           (skill.TempleteUid!=StarterSkill && (skill.TempleteUid!=LearnedDonor.SkillId || a.info.characterInstance.InstanceId!=-1)) ||
           a.info.characterInstance.KungfuInstances==null) return false;
        var learned=a.info.characterInstance.KungfuInstances;
        if(learned==null || learned.Count>64) return false;
        for(int i=0;i<learned.Count;i++) if(learned[i]?.Pointer==skill.Pointer) return true;
        return false;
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
        var roster=Manager.GetAllBattleActors(true);
        for(int i=0;i<roster.Count;i++)
        {
            var other=roster[i];
            if(other!=null && other.IsAlive && other.Pointer!=a.Pointer &&
                other.battleTeam==a.battleTeam && effect.Contains(other.actorPositionInt)) return false;
        }
        return true;
    }

    internal static string Attack(BattleActor a,BattleActor foe,int skillId) => skillId==StarterSkill &&
        !(a.info.characterInstance.InstanceId==-1 && a.info.characterInstance.KungfuInstances?.Count==2) ?
        FormattableString.Invariant($"attack:{foe.info.characterInstance.InstanceId}") :
        FormattableString.Invariant($"attack:{foe.info.characterInstance.InstanceId}:{skillId}");

    internal static int RequestedSkill(string choice)
    {
        var f=choice?.Split(':');
        if(f==null || f[0]!="attack")return 0;
        if(f.Length==2)return StarterSkill;
        if(f.Length!=3)return 0;
        return f[2] switch {"40201"=>StarterSkill,"40202"=>LearnedDonor.SkillId,_=>0};
    }
    private static string Move(Vector3Int cell) => FormattableString.Invariant($"move:{cell.x}:{cell.y}");
    private static int Dist(Vector3Int a,Vector3Int b) => Math.Abs(a.x-b.x)+Math.Abs(a.y-b.y);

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
        var foes=m.GetAllEnemies(a,true);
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
                if(!AllowsSelection(a,k) || foes==null) continue;
                var from=a.actorPositionInt;
                var area=k.GetCastArea(from);
                for(int j=0;j<Math.Min(foes.Count,4);j++)
                {
                    var f=foes[j];
                    if(!ValidEnemy(a,f)) continue;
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
        var foes=m.GetAllEnemies(a,true);
        if(foes==null || foes.Count==0 || foes.Count>16) return Array.Empty<string>();
        var enemies=new List<BattleActor>();
        for(int i=0;i<foes.Count;i++) if(ValidEnemy(a,foes[i])) enemies.Add(foes[i]);
        if(enemies.Count==0) return Array.Empty<string>();
        var result=new List<string>();
        foreach(int id in new[]{StarterSkill,LearnedDonor.SkillId})
        {
            var btn=SkillButton(a,id);
            if(btn!=null) foreach(var foe in enemies) if(InRange(a,foe,btn.m_CachedKungfu)) result.Add(Attack(a,foe,id));
        }
        var data=m.ActiveActorStateMachineData;
        var area=data.area;
        if(BattleControl.instance.actorControlState!=BattleControl.ActorControlState.Moving ||
           data.startPos!=a.actorPositionInt || area==null || area.Count>512) return result.ToArray();
        var cells=new List<Vector3Int>();
        foreach(var entry in area)
        {
            var cell=entry.Key;
            if(cell.z==a.actorPositionInt.z && cell!=a.actorPositionInt && m.GetActorOnTile(cell)==null &&
                !MapManager.Instance.IsBlock(cell)) cells.Add(cell);
        }
        result.AddRange(cells.OrderBy(cell=>enemies.Min(e=>Dist(cell,e.actorPositionInt)))
            .ThenBy(cell=>cell.x).ThenBy(cell=>cell.y).Take(6).Select(Move));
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
            var foes=m.GetAllEnemies(a,true);
            for(int i=0;i<foes.Count;i++)
            {
                var foe=foes[i];
                int id=RequestedSkill(choice);
                if(!ValidEnemy(a,foe) || Attack(a,foe,id)!=choice) continue;
                var button=SkillButton(a,id);
                if(!button) break;
                var skill=button.m_CachedKungfu;
                button.OnClick();
                if(c.actorControlState!=BattleControl.ActorControlState.KungfuTageting || c.cachedSelectedKungfu?.Pointer!=skill.Pointer) break;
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
