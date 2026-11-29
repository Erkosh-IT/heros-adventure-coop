using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using HerosAdventureCoop.Battle;
using HerosAdventureCoop.QA;
using UnityEngine;
using WuLin;

[assembly: AssemblyVersion("0.10.4.0")]

namespace HerosAdventureCoop;

[BepInPlugin("local.herosadventure.coop.battlepilot","Hero's Adventure Training Battle Pilot","0.10.4")]
[BepInDependency("local.herosadventure.coop.diagnostics","0.10.0")]
public sealed class TrainingBattlePilot : BasePlugin
{
    private const string CoreId = "local.herosadventure.coop.diagnostics";
    private static ManualLogSource logger;
    private static Harmony hooks;
    private static Type runtime;
    private static bool host, requestedDuel;
    private static bool normalObserved, normalVolunteered, normalMaterialized;
    private static int thread;
    private static KeyCode hostKey, defenceKey;
    public static bool Enabled { get; private set; }

    public override void Load()
    {
        if (!Config.Bind("Pilot","Enabled",false,"Opt in to the offline Sandbox shopkeeper battle trial.").Value) return;
        logger = Log;
        try
        {
            var core = (BasePlugin)IL2CPPChainloader.Instance.Plugins[CoreId].Instance;
            var assembly = core.GetType().Assembly;
            using (var file = File.OpenRead(assembly.Location))
            using (var sha = SHA256.Create())
                if (Convert.ToHexString(sha.ComputeHash(file)) != PilotBuild.CoreHash) throw new InvalidDataException("Incompatible installed core DLL");
            runtime = assembly.GetType("HerosAdventureCoop.BattleRuntime", true);
            CompatibleObserver();
            var mode = Value<string>(core.Config,"Network","Mode");
            host = string.Equals(mode,"Host",StringComparison.OrdinalIgnoreCase);
            if (!host && !string.Equals(mode,"Join",StringComparison.OrdinalIgnoreCase) ||
                Value<string>(core.Config,"Network","IPv4") != "127.0.0.1" || !Value<bool>(core.Config,"Battle","Enabled"))
                throw new InvalidOperationException("The pinned core requires active loopback Host/Join and Battle.Enabled");
            hostKey=Config.Bind("Controls","HostDuelOrAccept",KeyCode.F7,"Host starts the shopkeeper duel or accepts the current volunteer.").Value;
            defenceKey=Config.Bind("Controls","JoinRest",KeyCode.F11,"Join selects one offered native Rest.").Value;
            if (hostKey is KeyCode.F9 or KeyCode.F10 or KeyCode.None || defenceKey is KeyCode.F9 or KeyCode.F10 or KeyCode.None)
                throw new InvalidOperationException("Choose keys distinct from the native observation and volunteer bindings");
            thread=Environment.CurrentManagedThreadId;
            NativeDefenceGate.Start(host,Value<int>(core.Config,"Network","Port"),Value<string>(core.Config,"Network","SessionToken"));
            hooks=new Harmony("local.herosadventure.coop.battlepilot.lifecycle");
            hooks.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update"),postfix:new HarmonyMethod(typeof(TrainingBattlePilot),nameof(Frame)));
            hooks.Patch(AccessTools.DeclaredMethod(runtime,"Volunteer"),postfix:new HarmonyMethod(typeof(TrainingBattlePilot),nameof(Volunteered)));
            Enabled=true;
            Log.LogInfo("Training battle pilot armed. Host " + hostKey + " duel/accept. Join F9 observe, F10 volunteer, " + defenceKey + " Rest.");
        }
        catch(Exception ex)
        {
            Enabled=false;
            hooks?.UnpatchSelf();
            NativeDefenceGate.Stop();
            Log.LogError("Training battle pilot unavailable: " + ex.GetBaseException().Message);
        }
    }

    private static T Value<T>(ConfigFile config,string section,string name) =>
        config.TryGetEntry<T>(section,name,out var entry) ? entry.Value : throw new InvalidDataException("Missing " + section + "." + name);

    private static void CompatibleObserver()
    {
        foreach(var path in Directory.EnumerateFiles(Paths.PluginPath,"HerosAdventureCoop.QA.NpcActions.dll",SearchOption.AllDirectories))
        {
            using var a=Mono.Cecil.AssemblyDefinition.ReadAssembly(path);
            var type=a.MainModule.GetType("HerosAdventureCoop.QA.BattleFixture");
            if(type == null || !type.Methods.Any(m=>m.Name=="ExternalGateSupported" && m.IsStatic && m.Parameters.Count==0 && m.ReturnType.FullName=="System.Boolean"))
                throw new InvalidOperationException("This QA observer can create a competing action controller");
        }
    }
    private static void Require(bool? hostOnly=null)
    {
        if(!Enabled || Environment.CurrentManagedThreadId!=thread || hostOnly.HasValue && host!=hostOnly.Value)
            throw new InvalidOperationException("Wrong role, thread or inactive training pilot");
    }
    private static bool Core(string method) => (bool)(AccessTools.DeclaredMethod(runtime,method)?.Invoke(null,null)
        ?? throw new MissingMethodException(runtime.FullName,method));
    private static void Volunteered(bool __result)
    {
        if(Enabled && !host && __result) NativeDefenceGate.Volunteer();
    }
    private static Guid normalEncounter;
    private static void AutoNormalEncounter()
    {
        Guid native = CandidateBattleIdentity.Native;
        if(native == Guid.Empty)
        {
            if(normalEncounter != Guid.Empty)
            {
                normalEncounter = Guid.Empty;
                normalObserved = normalVolunteered = normalMaterialized = false;
                CandidateEncounter.Reset();
            }
            return;
        }
        if(normalEncounter != native)
        {
            normalEncounter = native;
            normalObserved = normalVolunteered = normalMaterialized = false;
            CandidateEncounter.Reset();
        }
        if(host)
        {
            if(RoamingManager.HasInstance && !RoamingManager.IsRoamingMode &&
                BattleManager.HasInstance)
            {
                var manager=BattleManager.Instance;
                if(!manager.isBattleFinished && !BattleManager.isFriendlyDuel && !BattleManager.isStoryBattle)
                {
                    var roster=manager.GetAllBattleActors(true);
                    if(roster!=null && roster.Count==2)
                    {
                        BattleActor enemy=null;
                        foreach(var actor in roster)
                        {
                            if(actor?.info?.characterInstance!=null && actor.battleTeam==BattleTeamEnum.Enemy)
                            {enemy=actor;break;}
                        }
                        var character=enemy?.info?.characterInstance;
                        if(character!=null &&
                            CandidateEncounter.SelectNatural(manager.battleMapId,character.InstanceId,character.TempleteUid) &&
                            !normalMaterialized &&
                            !string.IsNullOrEmpty(CandidateBattleIdentity.Descriptor) &&
                            GuestStarterLoadout.Valid(CandidateBattleIdentity.Loadout))
                        {
                            NativeSummonTrial.Materialize(CandidateBattleIdentity.Descriptor,CandidateBattleIdentity.Loadout);
                            normalMaterialized=true;
                        }
                    }
                }
            }
            return;
        }
        if(!normalObserved)
        {
            if(NormalEncounterBridge.TryRead(CandidateBattleIdentity.Latest,out var normal) &&
                normal.Map==NormalEncounterBridge.LostForestMap)
            {
                if(Core("AcceptInvitation"))normalObserved=true;
            }
        }
        if(normalObserved && !normalVolunteered && CandidateBattleIdentity.Invitation==native)
        {
            if(Core("Volunteer"))
            {
                NativeDefenceGate.Volunteer();
                normalVolunteered=true;
            }
        }
    }
    private static void Frame()
    {
        if(!Enabled) return;
        try
        {
            NativeDefenceGate.Tick();
            UpdateJoinPanel();
            AutoNormalEncounter();
            if(host && Input.GetKeyDown(hostKey))
            {
                if(CandidateBattleIdentity.Native==Guid.Empty) StartDuel();
                else logger.LogInfo("Materialization " + Materialize());
            }
            if(!host && Input.GetKeyDown(defenceKey)) logger.LogInfo("Join native Rest request=" + RequestRest());
        }
        catch(Exception e){logger.LogWarning("Training action unavailable: " + e.GetBaseException().Message);}
    }

    private static PropertyInfo remoteState, completedState;
    private static bool uiUnavailable, uiHadState;
    private static long nextUiSample;
    private static void UpdateJoinPanel()
    {
        if (host || uiUnavailable || Environment.TickCount64 < nextUiSample) return;
        nextUiSample = Environment.TickCount64 + 100;
        try
        {
            remoteState ??= AccessTools.Property(runtime, "RemoteState");
            completedState ??= AccessTools.Property(runtime, "LastCompletedState");
            var encounter = CandidateBattleIdentity.Invitation;
            var active = (string)remoteState.GetValue(null);
            var terminal = (string)completedState.GetValue(null);
            bool hasState = !string.IsNullOrEmpty(active) || !string.IsNullOrEmpty(terminal);
            if (hasState || uiHadState)
                JoinBattlePanel.Tick(encounter, active, terminal, hasState && encounter != Guid.Empty ? NativeDefenceGate.Evidence() : null, RequestOfferedAction);
            uiHadState = hasState;
        }
        catch (Exception e)
        {
            uiUnavailable = true;
            logger.LogError("Join battle panel disabled: " + e.GetBaseException().Message);
            JoinBattlePanel.Dispose();
        }
    }

    private static bool RequestOfferedAction(Guid encounter, string ticket, string command)
    {
        if (host || encounter == Guid.Empty || encounter != CandidateBattleIdentity.Invitation || string.IsNullOrEmpty(ticket)) return false;
        using var gate = System.Text.Json.JsonDocument.Parse(NativeDefenceGate.Evidence());
        var current = gate.RootElement;
        return current.GetProperty("State").GetString() == "Offered" &&
            current.GetProperty("Encounter").GetGuid() == encounter &&
            string.Equals(current.GetProperty("Ticket").GetString(), ticket, StringComparison.Ordinal) &&
            NativeDefenceGate.Request(encounter, ticket, command);
    }

    public static void StartDuel()
    {
        Require(true);
        if(requestedDuel || !RoamingManager.HasInstance || !MapManager.HasInstance ||
            GameManager.IsLoadingMap || RoamingManager.IsTeleporting || RoamingManager.IsInStory || RoamingManager.PrepareToBattle ||
            !RoamingManager.IsRoamingMode || !RoamingManager.PlayerIsControlable || InteractiveUi.HasInstance() && InteractiveUi.IsActive())
            throw new InvalidOperationException("Expected Host roaming freely in a supported duel location");
        int map=MapManager.Instance.GetCurMapID();
        int resident=CandidateEncounter.Resident(map);
        if(resident==0) throw new InvalidOperationException("No supported duel resident on the current map");
        var matches=UnityEngine.Object.FindObjectsOfType<Npc>().Where(n=>n && n.gameObject.activeInHierarchy &&
            n.gameCharacterInstance?.TempleteUid==resident && n.gameCharacterInstance.InstanceId==resident &&
            n.gameCharacterInstance.CurMapId==map && !n.gameCharacterInstance.IsMainCharacter &&
            n.gameCharacterInstance.Templete?.NpcType.ToString()=="Neutual" &&
            string.IsNullOrEmpty(n.gameCharacterInstance.Templete.InteractiveGraph)).ToArray();
        if(matches.Length!=1) throw new InvalidOperationException("Missing unique native resident "+resident);
        var opponent=matches[0].gameCharacterInstance;
        if(resident==20841 && (opponent.CurHp!=300 || opponent.KungfuInstances==null || opponent.KungfuInstances.Count!=0))
            throw new InvalidOperationException("Physician does not match the observed training fixture");
        CandidateEncounter.Select(map,resident);
        requestedDuel=true;
        GameManager.Instance.StartDuelBattle(resident,false,true,0);
    }
    public static bool Observe() { Require(false); return Core("AcceptInvitation"); }
    public static bool Volunteer() { Require(false); return Core("Volunteer"); }
    public static string Materialize()
    {
        Require(true);
        if(!requestedDuel || !GuestStarterLoadout.Valid(CandidateBattleIdentity.Loadout))
            throw new InvalidOperationException("Await the authenticated starter volunteer in this duel");
        return NativeSummonTrial.Materialize(CandidateBattleIdentity.Descriptor,CandidateBattleIdentity.Loadout);
    }
    private static BattleActor ManualHostActor()
    {
        Require(true);
        if (!requestedDuel || CandidateBattleIdentity.Native == Guid.Empty || RoamingManager.IsRoamingMode ||
            !BattleManager.HasInstance || !PlayerTeamManager.HasInstance || !NativeDefenceWitness.ManualMode()) return null;
        var m = BattleManager.Instance;
        var actor = m.ActorInAction;
        var owner = PlayerTeamManager.Instance.PlayerDataInstance;
        var control = BattleControl.instance;
        return !m.isBattleFinished && BattleManager.isFriendlyDuel && !BattleManager.isStoryBattle &&
            actor != null && actor.IsInBattle && actor.IsAlive && !actor.isAI && owner != null && owner.IsMainCharacter &&
            actor.info?.characterInstance?.Pointer == owner.Pointer && actor.battleTeam == BattleTeamEnum.Player &&
            control && control.CouldInteractive() ? actor : null;
    }

    private static UnityEngine.UI.Button StockWait() =>
        UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>()
            .Where(b => b && b.isActiveAndEnabled && b.gameObject.activeInHierarchy &&
                b.name == "BattleExit_Wait" && b.IsInteractable() && b.onClick != null).SingleOrDefault();

    public static string NativeChoicesEvidence()
    {
        Require(true);
        var m=BattleManager.HasInstance ? BattleManager.Instance : null;
        return m && !RoamingManager.IsRoamingMode ? NativeCombatChoice.Describe(m.ActorInAction) : null;
    }

    // Read-only discovery on the disposable profile. No candidate becomes eligible for a duel here.
    public static string ResidentCandidates()
    {
        Require(true);
        if(!RoamingManager.IsRoamingMode || !GameCharacterManager.HasInstance) return "[]";
        var rows=new System.Collections.Generic.List<object>();
        var chars=GameCharacterManager.Instance.GetAllCharacters();
        while(chars.MoveNext())
        {
            var c=chars.Current;
            if(c==null || c.IsMainCharacter || c.Templete==null || c.CurMapId<=0 ||
                c.InstanceId!=c.TempleteUid || c.CurHp<240 || c.CurHp>1200 ||
                c.Templete.NpcType.ToString()!="Neutual" || !string.IsNullOrEmpty(c.Templete.InteractiveGraph)) continue;
            rows.Add(new {Id=c.InstanceId, Map=c.CurMapId, HP=c.CurHp, Skills=c.KungfuInstances?.Count});
            if(rows.Count>=150)break;
        }
        return System.Text.Json.JsonSerializer.Serialize(rows);
    }

    public static string HostChoices()
    {
        var actor = ManualHostActor();
        return System.Text.Json.JsonSerializer.Serialize(actor != null ? NativeCombatChoice.Options(actor).Concat(StockWait() ? new[]{"wait"} : Array.Empty<string>()).ToArray() : Array.Empty<string>());
    }

    public static void HostChoose(string command)
    {
        var actor = ManualHostActor();
        if (actor != null && command == "wait")
        {
            var button = StockWait();
            if (button) { button.onClick.Invoke(); return; }
        }
        if (actor == null || !NativeCombatChoice.Options(actor).Contains(command, StringComparer.Ordinal))
            throw new InvalidOperationException("Host action is unavailable for the current native actor.");
        NativeCombatChoice.Dispatch(actor, command);
    }

    public static bool RequestRest() { Require(false); return NativeDefenceGate.Request(); }
    public static string TestHostInputs() { Require(true); return NativeDefenceGate.TestHostInputs(); }
    public static string TestHostAuto() { Require(true); return NativeDefenceGate.TestHostAuto(); }
    public static string Evidence() => NativeDefenceGate.Evidence();
    public static string AfterTrial() { Require(true); return NativeSummonTrial.After(); }
    public override bool Unload()
    {
        if(!NativeDefenceGate.Stop()) return false;
        Enabled=false;
        JoinBattlePanel.Dispose();
        hooks?.UnpatchSelf();
        return true;
    }
}
