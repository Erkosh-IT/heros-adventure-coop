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
    internal static Guid RemoteInvitation => (Guid)Read("BattleRuntime", "RemoteInvitation");
    internal static bool IsAuthority => (bool)Read("BattleRuntime", "IsAuthority");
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
    private readonly int thread, counter, initialRosterCount;
    private readonly IntPtr manager, player, enemy;
    private readonly Dictionary<int, IntPtr> registry;
    private readonly IntPtr[] party;
    private GameCharacterInstance detached;
    private BattleActor bound;
    private IntPtr defenceEvent;
    private bool armedTurn;
    internal static string LastFailure { get; private set; }
    private static bool Fail(string reason) { LastFailure = reason; return false; }
    private static NativeDefenceWitness FailNull(string reason) { LastFailure = reason; return null; }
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

    private NativeDefenceWitness(BattleManager m, BattleActor host, BattleActor foe, int rosterCount)
    {
        encounter = CandidateBattleIdentity.Native;
        descriptor = CandidateBattleIdentity.Descriptor;
        loadout = CandidateBattleIdentity.Loadout;
        thread = Environment.CurrentManagedThreadId;
        initialRosterCount = rosterCount;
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

    internal static List<BattleActor> CombatRoster(BattleManager m)
    {
        var raw = m ? m.GetAllBattleActors(true) : null;
        if (raw == null) return null;
        var list = new List<BattleActor>();
        for (int i = 0; i < raw.Count; i++)
        {
            var a = raw[i];
            if (a?.info?.characterInstance != null &&
                WildEncounter.IsCombatParticipant((int)a.battleTeam, a.IsInBattle, a.IsDeadOnBattle))
                list.Add(a);
        }
        return list;
    }

    private static bool ValidLoadout(string value) =>
        GuestStarterLoadout.Valid(value) || (CandidateEncounter.Normal && WildLoadout.Valid(value));

    private static bool MatchesLoadout(GameCharacterInstance c, string expected)
    {
        if (CandidateEncounter.Normal && WildLoadout.TryParse(expected, out var wild))
            return c != null && c.InstanceId == -1 && c.TempleteUid == wild.Template && c.CurHp > 0;
        return GuestStarterLoadout.For(c, CandidateBattleIdentity.LearnedLoadout != null) == expected;
    }

    internal static NativeDefenceWitness BeforeCreation()
    {
        LastFailure = null;
        var m = LiveManager();
        if (!m || CandidateBattleIdentity.Native == Guid.Empty || CandidateBattleIdentity.Invitation != CandidateBattleIdentity.Native ||
            string.IsNullOrEmpty(CandidateBattleIdentity.Descriptor) || !ValidLoadout(CandidateBattleIdentity.Loadout) || RoamingManager.IsRoamingMode ||
            (!BattleManager.isFriendlyDuel && !CandidateEncounter.Normal) || BattleManager.isStoryBattle || m.isBattleFinished ||
            !GameCharacterManager.HasInstance || !PlayerTeamManager.HasInstance || !ManualMode())
            return FailNull($"precondition(manager={m != null},native={CandidateBattleIdentity.Native != Guid.Empty},invMatch={CandidateBattleIdentity.Invitation == CandidateBattleIdentity.Native},desc={!string.IsNullOrEmpty(CandidateBattleIdentity.Descriptor)},loadoutValid={ValidLoadout(CandidateBattleIdentity.Loadout)},roaming={RoamingManager.IsRoamingMode},normal={CandidateEncounter.Normal},story={BattleManager.isStoryBattle},manual={ManualMode()})");
        var roster = CombatRoster(m);
        if (roster == null) return FailNull("combat-roster-null");
        bool isFriendlyDuel = BattleManager.isFriendlyDuel && !CandidateEncounter.Normal;
        if (isFriendlyDuel ? roster.Count != 2 : (roster.Count < 2 || roster.Count > 11))
            return FailNull($"roster-count={roster.Count}(friendly={isFriendlyDuel})");
        var host = m.ActorInAction;
        var main = PlayerTeamManager.Instance.PlayerDataInstance;
        if (host?.info?.characterInstance == null || main == null || host.info.characterInstance.Pointer != main.Pointer ||
            !main.IsMainCharacter || host.isAI || host.battleTeam != BattleTeamEnum.Player)
            return FailNull("host-actor-mismatch");
        bool seenHost = false;
        BattleActor foe = null;
        int aliveEnemies = 0;
        for (int i = 0; i < roster.Count; i++)
        {
            var a = roster[i];
            if (a == null) continue;
            if (a.Pointer == host.Pointer) { seenHost = true; continue; }
            if (a.battleTeam != BattleTeamEnum.Enemy) continue;
            var c = a.info?.characterInstance;
            if (c == null) return FailNull("enemy-char-null");
            if (isFriendlyDuel)
            {
                if (!CandidateEncounter.AllowedEnemy(c.InstanceId, c.TempleteUid)) return FailNull($"duel-enemy-disallowed({c.InstanceId}/{c.TempleteUid})");
                foe = a;
                aliveEnemies++;
            }
            else if (a.IsAlive)
            {
                if (!CandidateEncounter.AllowedNormalEnemy(c.InstanceId, c.TempleteUid)) return FailNull($"wild-enemy-disallowed({c.InstanceId}/{c.TempleteUid})");
                foe ??= a;
                aliveEnemies++;
            }
        }
        if (!seenHost || foe == null || aliveEnemies == 0) return FailNull($"roster-missing(seenHost={seenHost},foe={foe != null},aliveEnemies={aliveEnemies})");
        return new NativeDefenceWitness(m, host, foe, roster.Count);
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
        LastFailure = null;
        var m = LiveManager();
        if (!Context(m)) return Fail("context-mismatch");
        if (detached != null || factoryResult == null || factoryResult.InstanceId != -1)
            return Fail($"detached-state(alreadySet={detached != null},null={factoryResult == null},id={factoryResult?.InstanceId})");
        if (!MatchesLoadout(factoryResult, loadout)) return Fail($"loadout-mismatch(template={factoryResult.TempleteUid},hp={factoryResult.CurHp})");
        if (!PersonalIdentityUnchanged(factoryResult)) return Fail("personal-identity-changed");
        var roster = CombatRoster(m);
        if (roster == null || roster.Count != initialRosterCount) return Fail($"pre-attach-roster({roster?.Count ?? -1}!={initialRosterCount})");
        bool seenHost = false, seenEnemy = false;
        for (int i = 0; i < roster.Count; i++)
        {
            var a = roster[i];
            var c = a?.info?.characterInstance;
            if (c == null || c.Pointer == factoryResult.Pointer || c.InstanceId == factoryResult.InstanceId) return Fail("detached-alias-in-roster");
            seenHost |= a.Pointer == player;
            seenEnemy |= a.Pointer == enemy;
        }
        if (!seenHost || !seenEnemy) return Fail($"pre-attach-missing(seenHost={seenHost},seenEnemy={seenEnemy})");
        detached = factoryResult;
        return true;
    }

    internal bool Bind(BattleActor transient)
    {
        LastFailure = null;
        var m = LiveManager();
        if (!Context(m)) return Fail("context-mismatch");
        if (!ManualMode()) return Fail("not-manual-mode");
        if (bound != null || detached == null) return Fail($"bind-state(bound={bound != null},detached={detached != null})");
        if (transient?.info?.characterInstance?.Pointer != detached.Pointer) return Fail("transient-char-ptr-mismatch");
        if (transient.Pointer == player || transient.Pointer == enemy) return Fail("transient-aliases-host-or-enemy");
        if (transient.battleTeam != BattleTeamEnum.Player) return Fail($"transient-team={transient.battleTeam}");
        if (!transient.IsInBattle) return Fail("transient-not-in-battle");
        if (!transient.IsAlive) return Fail("transient-not-alive");
        if (!MatchesLoadout(detached, loadout)) return Fail($"bind-loadout-mismatch(hp={detached.CurHp})");
        if (!PersonalIdentityUnchanged(detached)) return Fail("bind-personal-identity-changed");
        if (!ExactRoster(m, transient, exactCount: true)) return Fail(LastFailure ?? "exact-roster-failed");
        bound = transient;
        return true;
    }

    private bool ExactRoster(BattleManager m, BattleActor transient, bool exactCount = false)
    {
        var roster = CombatRoster(m);
        bool isFriendlyDuel = BattleManager.isFriendlyDuel && !CandidateEncounter.Normal;
        bool countOk = (exactCount || isFriendlyDuel)
            ? (roster != null && roster.Count == initialRosterCount + 1)
            : (roster != null && roster.Count >= 2 && roster.Count <= 12);
        if (!countOk)
            return Fail($"exact-roster-count({roster?.Count ?? -1},expected={(exactCount || isFriendlyDuel ? (initialRosterCount + 1).ToString() : "2..12")},raw={m.GetAllBattleActors(true)?.Count ?? -1},inBattle={transient.IsInBattle})");
        if (m.GetActorOnTile(transient.actorPositionInt)?.Pointer != transient.Pointer)
            return Fail($"tile-actor-mismatch({transient.actorPositionInt})");
        bool seenHost = false, seenEnemy = false, seenGuest = false;
        for (int i = 0; i < roster.Count; ++i)
        {
            var a = roster[i];
            if (a?.info?.characterInstance == null) return Fail("roster-actor-char-null");
            seenHost |= a.Pointer == player;
            seenEnemy |= a.Pointer == enemy || (!isFriendlyDuel && a.battleTeam == BattleTeamEnum.Enemy);
            seenGuest |= a.Pointer == transient.Pointer;
            if (a.Pointer != transient.Pointer && a.info.characterInstance.InstanceId == detached.InstanceId) return Fail("duplicate-transient-id");
        }
        if (!seenHost || !seenEnemy || !seenGuest)
            return Fail($"exact-roster-missing(seenHost={seenHost},seenEnemy={seenEnemy},seenGuest={seenGuest})");
        return true;
    }

    internal bool ObserveBoundTurn(bool verifyRegistry = false)
    {
        LastFailure = null;
        var m = LiveManager();
        var control = BattleControl.instance;
        if (!Context(m)) return Fail("context-mismatch");
        if (bound == null) return Fail("bound-null");
        if (!control) return Fail("control-null");
        if (m.ActorInAction?.Pointer != bound.Pointer) return Fail("actor-in-action-not-bound");
        if (bound.info?.characterInstance?.Pointer != detached.Pointer) return Fail("detached-ptr-mismatch");
        if (!bound.IsInBattle) return Fail("bound-not-in-battle");
        if (!bound.IsAlive) return Fail("bound-not-alive");
        if (bound.isAI) return Fail("bound-is-ai");
        if (control.IsAutoBattle || control.m_HasUndealtAutoBattle) return Fail("auto-battle");
        if (m.IsAdditionAction()) return Fail("addition-action");
        if (control.isDebuggingControl || control.m_IsNormalAttackAssisting) return Fail("debug-or-assist");
        if (!control.CouldInteractive()) return Fail("not-interactive");
        if (control.actorControlState is not (BattleControl.ActorControlState.BehaviourSelecting or BattleControl.ActorControlState.Moving))
            return Fail($"control-state={control.actorControlState}");
        if (!ExactRoster(m, bound)) return Fail(LastFailure ?? "exact-roster-failed");
        var data = GameCharacterManager.Instance.SaveData;
        if (data.createdInstanceCount != counter || data.createdCharacter.Count != registry.Count ||
            data.createdCharacter.ContainsKey(detached.InstanceId) || PlayerTeamManager.Instance.TeamSize != party.Length ||
            verifyRegistry && !PersonalIdentityUnchanged(detached))
            return Fail("persistent-identity-changed");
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
    internal BattleActor EnemyActorFor(int instanceId)
    {
        var m=LiveManager();
        if(!Context(m) || instanceId<=0)return null;
        var roster=CombatRoster(m);
        bool isFriendlyDuel=BattleManager.isFriendlyDuel && !CandidateEncounter.Normal;
        if(roster==null || (isFriendlyDuel ? roster.Count!=initialRosterCount + 1 : (roster.Count<2 || roster.Count>12)))return null;
        for(int i=0;i<roster.Count;i++)
        {
            var a=roster[i];
            if(a?.info?.characterInstance==null || !a.IsAlive || a.battleTeam!=BattleTeamEnum.Enemy)continue;
            if(a.info.characterInstance.InstanceId!=instanceId)continue;
            if(isFriendlyDuel && a.Pointer!=enemy)continue;
            return a;
        }
        return null;
    }
    private BattleActor LiveEnemy()
    {
        var m=LiveManager();
        if(!Context(m))return null;
        var roster=CombatRoster(m);
        if(roster==null || roster.Count!=initialRosterCount + 1)return null;
        BattleActor fallback=null;
        bool isFriendlyDuel=BattleManager.isFriendlyDuel && !CandidateEncounter.Normal;
        for(int i=0;i<roster.Count;i++)
        {
            var a=roster[i];
            if(a?.Pointer==enemy && a.IsAlive)return a;
            if(!isFriendlyDuel && fallback==null && a!=null && a.battleTeam==BattleTeamEnum.Enemy && a.IsAlive)fallback=a;
        }
        return fallback;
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
