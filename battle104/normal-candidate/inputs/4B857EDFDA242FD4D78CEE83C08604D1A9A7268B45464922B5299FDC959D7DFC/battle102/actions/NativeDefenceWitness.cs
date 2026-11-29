using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using WuLin;

namespace HerosAdventureCoop.Battle;

// The QA observer and the installed candidate are separate assemblies.
// Resolve the one installed candidate instance, including its authenticated peer state.
internal static class CandidateBattleIdentity
{
    private static readonly Assembly installed = AppDomain.CurrentDomain.GetAssemblies()
        .Single(a => a.GetName().Name == "HerosAdventureCoop.Diagnostics");
    private static readonly Dictionary<string, PropertyInfo> members = new();
    private static object Read(string type, string member)
    {
        var key = type + "." + member;
        if (!members.TryGetValue(key, out var prop))
        {
            prop = installed.GetType("HerosAdventureCoop." + type, true).GetProperty(member, BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingMemberException(key);
            members.Add(key, prop);
        }
        return prop.GetValue(null);
    }
    internal static Guid Completed => (Guid)Read("BattleProbe", "CompletedEncounter");
    internal static Guid Native => (Guid)Read("BattleProbe", "Encounter");
    internal static string Latest => (string)Read("BattleProbe", "Latest");
    internal static Guid Invitation => (Guid)Read("BattleRuntime", "Invitation");
    internal static string Descriptor => (string)Read("BattleRuntime", "VolunteerDescriptor");
    internal static string CoreLoadout => (string)Read("BattleRuntime", "VolunteerLoadout");
    internal static string LearnedLoadout => string.IsNullOrEmpty(CoreLoadout)
        ? LearnedDonor.Resolve(HerosAdventureCoop.QA.NativeDefenceGate.DonorProof,Descriptor) : null;
    internal static string Loadout => LearnedLoadout ?? CoreLoadout;
}

// Dormant, read-only trial adapter. Capture before a stock temporary factory call,
// identify its fresh detached return, then bind only the exact native actor created for it.
// No local player, party member, NPC or actor discovered by template alone can be bound.
internal sealed class NativeDefenceWitness
{
    private readonly Guid encounter;
    private readonly string descriptor, loadout;
    private readonly int thread, counter;
    private readonly IntPtr manager, player, enemy;
    private readonly Dictionary<int, IntPtr> registry;
    private readonly IntPtr[] party;
    private GameCharacterInstance detached;
    private BattleActor bound;
    private IntPtr defenceEvent;
    private bool armedTurn;
    private static BattleManager LiveManager()
    {
        var current = BattleManager.instance;
        return current || !BattleManager.HasInstance ? current : BattleManager.Instance;
    }
    internal static bool ManualMode()
    {
        var control=BattleControl.instance;
        return control && !control.IsAutoBattle && !control.m_HasUndealtAutoBattle &&
            control.autoBattleState == SettingManager.AutoBattleStage.Manual;
    }

    private NativeDefenceWitness(BattleManager m, BattleActor host, BattleActor foe)
    {
        encounter = CandidateBattleIdentity.Native;
        descriptor = CandidateBattleIdentity.Descriptor;
        loadout = CandidateBattleIdentity.Loadout;
        thread = Environment.CurrentManagedThreadId;
        manager = m.Pointer;
        player = host.Pointer;
        enemy = foe.Pointer;
        var data = GameCharacterManager.Instance.SaveData;
        counter = data.createdInstanceCount;
        var registered = data.createdCharacter;
        if (registered == null || registered.Count > 8192) throw new InvalidOperationException("Unsupported character registry");
        registry = new Dictionary<int, IntPtr>(registered.Count);
        foreach (var row in registered) registry.Add(row.Key, row.Value?.Pointer ?? IntPtr.Zero);
        var team = PlayerTeamManager.Instance;
        if (team.TeamSize < 0 || team.TeamSize > 32) throw new InvalidOperationException("Unsupported party");
        party = new IntPtr[team.TeamSize];
        for (int i = 0; i < party.Length; ++i)
            party[i] = team.GetTeamMemberByIndex(i)?.Pointer ?? throw new InvalidOperationException("Unresolved party member");
    }

    internal static NativeDefenceWitness BeforeCreation()
    {
        var m = LiveManager();
        if (!m || CandidateBattleIdentity.Native == Guid.Empty || CandidateBattleIdentity.Invitation != CandidateBattleIdentity.Native ||
            string.IsNullOrEmpty(CandidateBattleIdentity.Descriptor) || !GuestStarterLoadout.Valid(CandidateBattleIdentity.Loadout) || RoamingManager.IsRoamingMode ||
            (!BattleManager.isFriendlyDuel && !CandidateEncounter.Normal) || BattleManager.isStoryBattle || m.isBattleFinished ||
            !GameCharacterManager.HasInstance || !PlayerTeamManager.HasInstance || !ManualMode()) return null;
        var roster = m.GetAllBattleActors(true);
        if (roster == null || roster.Count != 2) return null;
        var host = m.ActorInAction;
        var main = PlayerTeamManager.Instance.PlayerDataInstance;
        if (host?.info?.characterInstance == null || main == null || host.info.characterInstance.Pointer != main.Pointer ||
            !main.IsMainCharacter || host.isAI || host.battleTeam != BattleTeamEnum.Player ||
            roster[0].Pointer != host.Pointer && roster[1].Pointer != host.Pointer) return null;
        var foe = roster[0].Pointer == host.Pointer ? roster[1] : roster[0];
        if (foe?.info?.characterInstance == null || foe.battleTeam != BattleTeamEnum.Enemy) return null;
        var foeCharacter = foe.info.characterInstance;
        bool allowed = BattleManager.isFriendlyDuel
            ? CandidateEncounter.AllowedEnemy(foeCharacter.InstanceId, foeCharacter.TempleteUid)
            : CandidateEncounter.AllowedNormalEnemy(foeCharacter.InstanceId, foeCharacter.TempleteUid);
        if (!allowed) return null;
        return new NativeDefenceWitness(m, host, foe);
    }

    private bool Context(BattleManager m) => Environment.CurrentManagedThreadId == thread && m &&
        m.Pointer == manager && !m.isBattleFinished && !RoamingManager.IsRoamingMode &&
            (BattleManager.isFriendlyDuel || CandidateEncounter.Normal) &&
        !BattleManager.isStoryBattle && CandidateBattleIdentity.Native == encounter && CandidateBattleIdentity.Invitation == encounter &&
        CandidateBattleIdentity.Descriptor == descriptor && CandidateBattleIdentity.Loadout == loadout &&
        GameCharacterManager.HasInstance && PlayerTeamManager.HasInstance;

    private bool PersonalIdentityUnchanged(GameCharacterInstance candidate)
    {
        var save = GameCharacterManager.Instance.SaveData;
        var current = save.createdCharacter;
        if (save.createdInstanceCount != counter || current == null || current.Count != registry.Count ||
            current.ContainsKey(candidate.InstanceId) || PlayerTeamManager.Instance.PlayerDataInstance?.Pointer == candidate.Pointer)
            return false;
        foreach (var entry in current)
        {
            var ptr = entry.Value?.Pointer ?? IntPtr.Zero;
            if (ptr == candidate.Pointer || !registry.TryGetValue(entry.Key, out var before) || ptr != before) return false;
        }
        var team = PlayerTeamManager.Instance;
        if (team.TeamSize != party.Length) return false;
        for (int i = 0; i < party.Length; i++)
            if (party[i] == candidate.Pointer || team.GetTeamMemberByIndex(i)?.Pointer != party[i]) return false;
        return true;
    }

    // Supply the return value immediately after the isolated stock factory call, before attaching.
    // A native main-character template can appear on the detached copy, so pointer identity and
    // all party/registry memberships are checked independently.
    internal bool IdentifyDetached(GameCharacterInstance factoryResult)
    {
        var m = LiveManager();
        if (!Context(m) || detached != null || factoryResult == null || factoryResult.InstanceId != -1 ||
            GuestStarterLoadout.For(factoryResult,CandidateBattleIdentity.LearnedLoadout!=null) != loadout ||
            !PersonalIdentityUnchanged(factoryResult)) return false;
        var roster = m.GetAllBattleActors(true);
        if (roster == null || roster.Count != 2) return false;
        bool seenHost = false, seenEnemy = false;
        for (int i = 0; i < roster.Count; i++)
        {
            var a = roster[i];
            var c = a?.info?.characterInstance;
            if (c == null || c.Pointer == factoryResult.Pointer || c.InstanceId == factoryResult.InstanceId) return false;
            seenHost |= a.Pointer == player;
            seenEnemy |= a.Pointer == enemy;
        }
        if (!seenHost || !seenEnemy) return false;
        detached = factoryResult;
        return true;
    }

    internal bool Bind(BattleActor transient)
    {
        var m = LiveManager();
        if (!Context(m) || !ManualMode() || bound != null || detached == null || transient?.info?.characterInstance?.Pointer != detached.Pointer ||
            transient.Pointer == player || transient.Pointer == enemy || transient.battleTeam != BattleTeamEnum.Player ||
            !transient.IsInBattle || !transient.IsAlive || GuestStarterLoadout.For(detached,CandidateBattleIdentity.LearnedLoadout!=null) != loadout ||
            !PersonalIdentityUnchanged(detached) || !ExactRoster(m, transient)) return false;
        bound = transient;
        return true;
    }

    private bool ExactRoster(BattleManager m, BattleActor transient)
    {
        var roster = m.GetAllBattleActors(true);
        if (roster == null || roster.Count != 3 || m.GetActorOnTile(transient.actorPositionInt)?.Pointer != transient.Pointer) return false;
        bool seenHost = false, seenEnemy = false, seenGuest = false;
        for (int i = 0; i < roster.Count; ++i)
        {
            var a = roster[i];
            if (a?.info?.characterInstance == null) return false;
            seenHost |= a.Pointer == player;
            seenEnemy |= a.Pointer == enemy;
            seenGuest |= a.Pointer == transient.Pointer;
            if (a.Pointer != transient.Pointer && a.info.characterInstance.InstanceId == detached.InstanceId) return false;
        }
        return seenHost && seenEnemy && seenGuest;
    }

    internal bool ObserveBoundTurn(bool verifyRegistry = false)
    {
        var m = LiveManager();
        var control = BattleControl.instance;
        if (!Context(m) || bound == null || !control || m.ActorInAction?.Pointer != bound.Pointer ||
            bound.info?.characterInstance?.Pointer != detached.Pointer || !bound.IsInBattle || !bound.IsAlive ||
            bound.isAI || control.IsAutoBattle || control.m_HasUndealtAutoBattle || m.IsAdditionAction() ||
            control.isDebuggingControl || control.m_IsNormalAttackAssisting || !control.CouldInteractive() ||
            control.actorControlState is not (BattleControl.ActorControlState.BehaviourSelecting or BattleControl.ActorControlState.Moving) ||
            !ExactRoster(m, bound)) return false;
        var data = GameCharacterManager.Instance.SaveData;
        if (data.createdInstanceCount != counter || data.createdCharacter.Count != registry.Count ||
            data.createdCharacter.ContainsKey(detached.InstanceId) || PlayerTeamManager.Instance.TeamSize != party.Length ||
            verifyRegistry && !PersonalIdentityUnchanged(detached)) return false;
        armedTurn = true;
        return true;
    }

    // Input to this observer must come from a native completed action event. Its existence
    // plus a subsequent scheduler handoff proves a Defence occurred, independent of who clicked.
    internal bool ObserveWidgetEvent(ActorActionBattleFieldEvent nativeEvent, BattleActorActionType expected)
    {
        if (!Context(LiveManager()) || !armedTurn || defenceEvent != IntPtr.Zero ||
            nativeEvent?.dealerActor?.Pointer != bound.Pointer ||
            !IsStockWaitOrRest(nativeEvent.kungfuActionCastData) || nativeEvent.kungfuActionCastData.battleActorActionType != expected) return false;
        defenceEvent = nativeEvent.Pointer;
        return true;
    }

    internal bool ObservedHandoff()
    {
        var m = LiveManager();
        if (!Context(m) || defenceEvent == IntPtr.Zero || !ExactRoster(m, bound) || !PersonalIdentityUnchanged(detached)) return false;
        var next = m.ActorInAction;
        return next != null && next.Pointer != bound.Pointer && next.IsInBattle && next.IsAlive;
    }

    // Once a projected combatant is bound, losing consent or network connectivity must
    // never hand its native manual turn to Host. Passive reactions are left to the engine.
    internal bool IsManualOwnedTurn()
    {
        var m = LiveManager();
        return Environment.CurrentManagedThreadId == thread && bound != null && m && m.Pointer == manager &&
            CandidateBattleIdentity.Native == encounter && !m.isBattleFinished && !RoamingManager.IsRoamingMode &&
            m.ActorInAction?.Pointer == bound.Pointer && bound.info?.characterInstance?.Pointer == detached.Pointer &&
            bound.IsInBattle && bound.IsAlive && !m.IsAdditionAction();
    }

    internal bool ManualHostTurn()
    {
        var m=LiveManager();
        return Context(m) && bound != null && ManualMode() && m.ActorInAction?.Pointer==player &&
            !m.ActorInAction.isAI && !bound.isAI && !m.IsAdditionAction() && ExactRoster(m,bound);
    }
    internal BattleActor BoundActor => bound;
    internal BattleActor EnemyActor => LiveEnemy();
    private BattleActor LiveEnemy()
    {
        var m=LiveManager();
        if(!Context(m))return null;
        var roster=m.GetAllBattleActors(true);
        if(roster==null || roster.Count!=3)return null;
        for(int i=0;i<roster.Count;i++)if(roster[i]?.Pointer==enemy)return roster[i];
        return null;
    }
    internal void BeginChoice()
    {
        if(!ObserveBoundTurn(true))throw new InvalidOperationException("Lost bound native fighter");
        defenceEvent=IntPtr.Zero;
    }
    internal bool ObserveSkillEvent(ActorActionBattleFieldEvent e, string choice)
    {
        if(!Context(LiveManager()) || !armedTurn || defenceEvent!=IntPtr.Zero || e?.dealerActor?.Pointer!=bound.Pointer ||
            !HerosAdventureCoop.QA.NativeCombatChoice.AllowsCast(bound,choice,e.kungfuActionCastData))return false;
        defenceEvent=e.Pointer;
        return true;
    }
    internal bool MovedTo(int x,int y)
    {
        return ObserveBoundTurn(true) && bound.actorPositionInt.x==x && bound.actorPositionInt.y==y;
    }
    internal bool HandoffOrTerminal()
    {
        if(defenceEvent==IntPtr.Zero)return false;
        return CandidateBattleIdentity.Completed==encounter || ObservedHandoff();
    }
    internal long BoundActorPointer => bound?.Pointer.ToInt64() ?? 0;
    internal bool BindingLive => bound != null && encounter == CandidateBattleIdentity.Native && !RoamingManager.IsRoamingMode;
    internal long CommittedEvent => defenceEvent.ToInt64();

    internal bool MatchesSample(string state)
    {
        if (string.IsNullOrEmpty(state) || !IsManualOwnedTurn()) return false;
        var c=bound.info.characterInstance;
        var grid=bound.actorPositionInt;
        return BoundTurnSample.Matches(state,LiveManager().battleMapId,c.InstanceId,c.TempleteUid,(int)bound.battleTeam,
            grid.x,grid.y,bound.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp),
            bound.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep));
    }
    // The visible stock Rest handler zero-initializes its cast and sets type 1 at 0xA76D14.
    internal static bool IsStockWaitOrRest(KungfuActionCastData cast) => cast != null &&
        (cast.battleActorActionType == BattleActorActionType.Rest || cast.battleActorActionType == BattleActorActionType.Wait) &&
        cast.kungfuInstance == null;
}
