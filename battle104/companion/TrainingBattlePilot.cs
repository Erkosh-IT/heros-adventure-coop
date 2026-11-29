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
using HerosAdventureCoop.Net;
using HerosAdventureCoop.QA;
using UnityEngine;
using WuLin;

[assembly: AssemblyVersion("0.10.7.0")]

namespace HerosAdventureCoop;

[BepInPlugin("local.herosadventure.coop.battlepilot","Hero's Adventure Training Battle Pilot","0.10.7")]
[BepInDependency("local.herosadventure.coop.diagnostics","0.10.0")]
public sealed class TrainingBattlePilot : BasePlugin
{
    private const string CoreId = "local.herosadventure.coop.diagnostics";
    private static ManualLogSource logger;
    private static Harmony hooks;
    private static Type runtime;
    private static bool host, requestedDuel;
    private static bool normalObserved, normalVolunteered, normalMaterialized;
    private static Guid volunteerSubmitted;
    private static int thread;
    private static KeyCode hostKey, defenceKey, observeKey, volunteerKey;
    public static bool Enabled { get; private set; }
    internal static string VolunteerKeyLabel => volunteerKey.ToString();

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
            var cfgPort = Value<int>(core.Config,"Network","Port");
            var cfgTok = Value<string>(core.Config,"Network","SessionToken");
            var net = CoopNetworkPolicy.LoadFromBepInExRoot(Paths.BepInExRootPath, host, cfgPort, cfgTok, out _, out var pilotNetWarn);
            if (!string.IsNullOrEmpty(pilotNetWarn))
                Log.LogWarning("COOP NETWORK PILOT WARNING " + pilotNetWarn);
            CoopNetworkRuntime.Active = net;
            if (!host && !string.Equals(mode,"Join",StringComparison.OrdinalIgnoreCase) ||
                (!net.AllowNonLoopback && Value<string>(core.Config,"Network","IPv4") != "127.0.0.1") ||
                !Value<bool>(core.Config,"Battle","Enabled"))
                throw new InvalidOperationException("The pinned core requires active loopback or validated LanVpn Host/Join and Battle.Enabled");
            hostKey=Config.Bind("Controls","HostDuelOrAccept",KeyCode.F7,"Host starts the shopkeeper duel or accepts the current volunteer.").Value;
            defenceKey=Config.Bind("Controls","JoinRest",KeyCode.F11,"Join selects one offered native Rest.").Value;
            var observeEntry=Config.Bind("Controls","JoinObserve",KeyCode.Comma,"Join observes the current Host encounter; comma avoids the native Relations key.");
            observeKey=observeEntry.Value;
            // Migrate the previous experimental default, which opens native Relations.
            if(observeKey==KeyCode.O){observeKey=KeyCode.Comma;observeEntry.Value=observeKey;Config.Save();}
            volunteerKey=Config.Bind("Controls","JoinVolunteer",KeyCode.V,"Join volunteers its own fighter after observing; default V avoids laptop Fn keys.").Value;
            JoinBattleView.VolunteerKeyLabel=volunteerKey.ToString();
            if (hostKey is KeyCode.F9 or KeyCode.F10 or KeyCode.None || defenceKey is KeyCode.F9 or KeyCode.F10 or KeyCode.None ||
                observeKey is KeyCode.None or KeyCode.F9 or KeyCode.F10 || volunteerKey is KeyCode.None or KeyCode.F9 or KeyCode.F10 ||
                observeKey==volunteerKey || hostKey==observeKey || hostKey==volunteerKey || defenceKey==observeKey || defenceKey==volunteerKey)
                throw new InvalidOperationException("Choose keys distinct from the native observation and volunteer bindings");
            AccessTools.Property(runtime,"ObserveKeyLabel")?.SetValue(null,observeKey.ToString());
            thread=Environment.CurrentManagedThreadId;
            bool mirrorBattle = Config.Bind("Pilot", "MirrorBattle", true, "Mirror Class A Lost Forest wild encounters in a local native battle arena on Join.").Value;
            NativeDefenceGate.Start(host,net.BasePort,net.EffectiveToken,logger,net);
            MirrorBattleController.Initialize(mirrorBattle, host, runtime, logger);
            hooks=new Harmony("local.herosadventure.coop.battlepilot.lifecycle");
            hooks.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update"),postfix:new HarmonyMethod(typeof(TrainingBattlePilot),nameof(Frame)));
            volunteerSubmitted=Guid.Empty;
            hooks.Patch(AccessTools.DeclaredMethod(runtime,"Volunteer"),
                prefix:new HarmonyMethod(typeof(TrainingBattlePilot),nameof(GuardRepeatVolunteer)),
                postfix:new HarmonyMethod(typeof(TrainingBattlePilot),nameof(Volunteered)));
            Enabled=true;
            Log.LogInfo("Training battle pilot armed. Host " + hostKey + " duel/accept. Join " + observeKey + " observe, " + volunteerKey + " volunteer (natural Class A wild encounters need no key except these), " + defenceKey + " Rest. MirrorBattle=" + mirrorBattle + ".");
        }
        catch(Exception ex)
        {
            Enabled=false;
            MirrorBattleController.Shutdown();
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
    private static bool IsEncounterAuthority => !MirrorBattleController.MirrorActive && CandidateBattleIdentity.Native != Guid.Empty;
    private static bool GuardRepeatVolunteer(ref bool __result)
    {
        if(!Enabled || IsEncounterAuthority)return true;
        Guid id=CandidateBattleIdentity.RemoteInvitation;
        if(id==Guid.Empty || volunteerSubmitted!=id)return true;
        __result=true; // An already submitted volunteer is an idempotent local success.
        return false;
    }
    private static void Volunteered(bool __result)
    {
        if(!Enabled || IsEncounterAuthority || !__result)return;
        Guid id=CandidateBattleIdentity.RemoteInvitation;
        if(id==Guid.Empty || volunteerSubmitted==id)return;
        volunteerSubmitted=id; // Latch before the gate so retries cannot change the receipt.
        try { NativeDefenceGate.Volunteer(); }
        catch(Exception e) { logger.LogError("Volunteer gate setup failed after immutable request: "+e); }
    }
    private static Guid normalEncounter;
    private static bool classLogged, holdLogged;
    private static int roamingMapLatch;
    private static void AutoNormalEncounter()
    {
        bool isAuthority = IsEncounterAuthority;
        Guid activeEncounter = isAuthority ? CandidateBattleIdentity.Native : CandidateBattleIdentity.RemoteInvitation;
        if(activeEncounter == Guid.Empty)
        {
            if(normalEncounter != Guid.Empty)
            {
                normalEncounter = Guid.Empty;
                normalObserved = normalVolunteered = normalMaterialized = classLogged = holdLogged = false;
                CandidateEncounter.Reset();
            }
            return;
        }
        if(normalEncounter != activeEncounter)
        {
            normalEncounter = activeEncounter;
            normalObserved = normalVolunteered = normalMaterialized = classLogged = holdLogged = false;
            CandidateEncounter.Reset();
        }
        if(isAuthority)
        {
            if(RoamingManager.HasInstance && !RoamingManager.IsRoamingMode &&
                BattleManager.HasInstance)
            {
                var manager=BattleManager.Instance;
                // Real Lost Forest wild encounters run in BattleMode.Instant (1) with BattleManager.isFriendlyDuel == true;
                // exclude only Host-started town duels (requestedDuel) and BattleMode.Duel (2).
                if(!manager.isBattleFinished && !requestedDuel && BattleManager.curBattleMode!=BattleMode.Duel && !BattleManager.isStoryBattle)
                {
                    var roster=NativeDefenceWitness.CombatRoster(manager);
                    if(roster!=null && roster.Count>=2 && roster.Count<=11 && !normalMaterialized)
                    {
                        GameCharacterInstance firstEnemy=null;
                        GameCharacterInstance failedEnemy=null;
                        string classReason=null;
                        int aliveEnemies=0;
                        int mode=(int)BattleManager.curBattleMode;
                        foreach(var actor in roster)
                        {
                            var c=actor?.info?.characterInstance;
                            if(c==null || actor.battleTeam!=BattleTeamEnum.Enemy || !actor.IsAlive) continue;
                            aliveEnemies++;
                            firstEnemy ??= c;
                            var t=c.Templete;
                            string r=t==null ? "no-template" :
                                WildEncounter.NativeReason(c.TempleteUid,t.NpcType.ToString(),t.IsUnique,t.HasBossIndicator,t.SurviveInInstantBattle);
                            // Scope with the latched standard ROAMING map (v37); battleMapId is only an arena id.
                            if(r==null) WildEncounter.Supported(roamingMapLatch,c.TempleteUid,false,mode,out r);
                            if(r!=null && classReason==null){classReason=r;failedEnemy=c;}
                        }
                        var reportChar=failedEnemy ?? firstEnemy;
                        if(aliveEnemies>0 && reportChar!=null)
                        {
                            var tmpl=reportChar.Templete;
                            bool classA=classReason==null &&
                                (CandidateEncounter.Normal || CandidateEncounter.SelectNatural(roamingMapLatch,firstEnemy.InstanceId,firstEnemy.TempleteUid));
                            if(!classA && classReason==null) classReason="not-selectable";
                            if(!classLogged)
                            {
                                classLogged=true;
                                logger.LogInfo($"ENCOUNTER CLASS class={(classA?"A":"B")} reason={(classA?"native-fields-ok":classReason)} role={(host?"Host":"Join")} authority=true map={manager.battleMapId} rmap={roamingMapLatch} actors={roster.Count} enemies={aliveEnemies} template={reportChar.TempleteUid} npcType={tmpl?.NpcType} isUnique={tmpl?.IsUnique} boss={tmpl?.HasBossIndicator}");
                            }
                            var ct=BattleControl.instance;
                            var active=manager.ActorInAction;
                            bool manualMode=NativeDefenceWitness.ManualMode();
                            bool couldInteractive=ct && ct.CouldInteractive();
                            int controlState=ct ? (int)ct.actorControlState : -1;
                            bool hostTurnReady=couldInteractive &&
                                (controlState==0 || controlState==1) &&
                                active?.info?.characterInstance?.IsMainCharacter==true &&
                                active.IsInBattle && active.IsAlive && !active.isAI &&
                                active.battleTeam==BattleTeamEnum.Player;
                            string descriptor=CandidateBattleIdentity.Descriptor;
                            string coreLoadout=CandidateBattleIdentity.CoreLoadout;
                            string donorProof=NativeDefenceGate.DonorProof;
                            string loadout=CandidateBattleIdentity.Loadout;
                            bool loadoutValid=GuestStarterLoadout.Valid(loadout) || WildLoadout.Valid(loadout);
                            if(classA && !string.IsNullOrEmpty(descriptor))
                            {
                                bool peerSameMap = true;
                                try
                                {
                                    var sameMapMethod = AccessTools.Method(runtime, "IsPeerOnSameMap", new[] { typeof(int) });
                                    if (sameMapMethod != null) peerSameMap = (bool)sameMapMethod.Invoke(null, new object[] { roamingMapLatch });
                                }
                                catch { }
                                if (!peerSameMap)
                                {
                                    if (!holdLogged)
                                    {
                                        holdLogged = true;
                                        logger.LogInfo($"COOP BATTLE SKIPPED reason=peer-different-map rmap={roamingMapLatch} (solo battle)");
                                    }
                                }
                                else if(manualMode && hostTurnReady && loadoutValid)
                                {
                                    normalMaterialized=true; // One attempt per encounter once Authority's turn is interactive and manual.
                                    try { MaterializeReceived("supported-wild"); }
                                    catch(Exception e) { logger.LogError("MATERIALIZE supported-wild failed: " + e.GetBaseException().Message); }
                                }
                                else if(!holdLogged)
                                {
                                    holdLogged=true;
                                    string holdReason=!manualMode ? "not-manual-mode" : !hostTurnReady ? "host-turn-not-ready" : string.IsNullOrEmpty(loadout) ? "missing-loadout" : "invalid-loadout";
                                    logger.LogWarning($"MATERIALIZE HOLD reason={holdReason} manualMode={manualMode} hostTurnReady={hostTurnReady} couldInteractive={couldInteractive} controlState={controlState} coreLoadoutLen={coreLoadout?.Length ?? 0} donorProofLen={donorProof?.Length ?? 0} loadoutValid={loadoutValid}");
                                }
                            }
                        }
                    }
                }
            }
            return;
        }
        // Guest: Authority only sends an invitation for allowlisted encounters. Auto-observe to read RemoteState,
        // then auto-volunteer only if RemoteState passes Class A wild classification.
        if(!normalObserved)
        {
            if(Core("AcceptInvitation")) normalObserved=true;
        }
        if(normalObserved && !normalVolunteered && !classLogged)
        {
            remoteState ??= AccessTools.Property(runtime, "RemoteState");
            string latest=(string)remoteState.GetValue(null);
            if(string.IsNullOrEmpty(latest)) return;
            if(NormalEncounterBridge.TryRead(latest,out var normal,out var joinReason))
            {
                int liveMap = MapManager.HasInstance ? MapManager.Instance.GetCurMapID() : roamingMapLatch;
                bool liveWorld = liveMap > 0 && MapManager.HasInstance && MapManager.Instance.IsWorldMapID(liveMap);
                if (!CoopMapPolicy.CanAcceptBattleInvite(liveMap, liveWorld, GameManager.IsLoadingMap, normal.Map))
                {
                    classLogged = true;
                    logger.LogInfo($"MIRROR INVITE REJECTED reason=map-mismatch localMap={liveMap} world={liveWorld} loading={GameManager.IsLoadingMap} inviteRmap={normal.Map}");
                    return;
                }
                classLogged=true;
                logger.LogInfo($"ENCOUNTER CLASS class=A reason=snapshot-allowlisted role={(host?"Host":"Join")} authority=false rmap={normal.Map} template={normal.EnemyTemplate}");
                if(Core("Volunteer"))
                {
                    NativeDefenceGate.EnsureVolunteered(activeEncounter);
                    normalVolunteered=true;
                }
            }
            else
            {
                classLogged=true;
                logger.LogInfo($"ENCOUNTER CLASS class=B reason={joinReason} role={(host?"Host":"Join")} authority=false (no auto-volunteer)");
            }
        }
    }
    private static void Frame()
    {
        if(!Enabled) return;
        try
        {
            if(RoamingManager.HasInstance && RoamingManager.IsRoamingMode && MapManager.HasInstance && !GameManager.IsLoadingMap)
            {
                int curMap = MapManager.Instance.GetCurMapID();
                bool isWorld = curMap > 0 && MapManager.Instance.IsWorldMapID(curMap);
                roamingMapLatch = CoopMapPolicy.IsStandardRoamingMap(curMap, isWorld) ? curMap : 0;
            }
            NativeDefenceGate.Tick();
            UpdateJoinPanel();
            AutoNormalEncounter();
            bool isAuthority = IsEncounterAuthority;
            if (isAuthority)
            {
                MirrorBattleController.ClearPendingPostBattle();
            }
            else
            {
                remoteState ??= AccessTools.Property(runtime, "RemoteState");
                completedState ??= AccessTools.Property(runtime, "LastCompletedState");
                completedEncounter ??= AccessTools.Property(runtime, "LastCompletedEncounter");
                completedRewards ??= AccessTools.Property(runtime, "LastCompletedRewards");
                var inv = CandidateBattleIdentity.RemoteInvitation;
                MirrorBattleController.Tick(
                    inv,
                    (string)remoteState.GetValue(null),
                    (string)completedState.GetValue(null),
                    completedEncounter != null ? (Guid)completedEncounter.GetValue(null) : Guid.Empty,
                    (string)completedRewards?.GetValue(null),
                    roamingMapLatch,
                    inv != Guid.Empty ? NativeDefenceGate.Evidence() : null,
                    RequestOfferedAction);
            }
            if(!isAuthority && Input.GetKeyDown(observeKey))
                logger.LogInfo("Guest observe key="+observeKey+" accepted="+Core("AcceptInvitation"));
            if(!isAuthority && Input.GetKeyDown(volunteerKey))
                logger.LogInfo("Guest volunteer key="+volunteerKey+" accepted="+Core("Volunteer"));
            if(host && Input.GetKeyDown(hostKey))
            {
                if(CandidateBattleIdentity.Native==Guid.Empty) StartDuel();
                else MaterializeWithEvidence();
            }
            if(!isAuthority && Input.GetKeyDown(defenceKey)) logger.LogInfo("Guest native Rest request=" + NativeDefenceGate.Request());
        }
        catch(Exception e){logger.LogWarning("Training action unavailable: " + e.GetBaseException().Message);}
    }

    private static string MaterializeReceived(string source)
    {
        try
        {
            string result=NativeSummonTrial.Materialize(CandidateBattleIdentity.Descriptor,CandidateBattleIdentity.Loadout,host ? "Host" : "Join");
            using var doc=System.Text.Json.JsonDocument.Parse(result);
            var root=doc.RootElement;
            string status=root.TryGetProperty("Status",out var s)?s.GetString():"unknown";
            if(status!="ATTACHED_BOUNDED_MATCH")
                throw new InvalidOperationException("Native summon was held: "+status);
            int hp=root.TryGetProperty("NativeHp",out var hpValue)?hpValue.GetInt32():0;
            int hpMax=root.TryGetProperty("NativeHpMax",out var hpMaxValue)?hpMaxValue.GetInt32():hp;
            int ep=root.TryGetProperty("NativeEp",out var epValue)?epValue.GetInt32():0;
            int epMax=root.TryGetProperty("NativeEpMax",out var epMaxValue)?epMaxValue.GetInt32():ep;
            int ver=root.TryGetProperty("LoadoutVersion",out var verValue)?verValue.GetInt32():0;
            int lvl=root.TryGetProperty("Level",out var lvlValue)?lvlValue.GetInt32():1;
            int traits=root.TryGetProperty("TraitsCount",out var trValue)?trValue.GetInt32():0;
            int equips=root.TryGetProperty("EquipsCount",out var eqValue)?eqValue.GetInt32():0;
            int skills=root.TryGetProperty("SkillsCount",out var skValue)?skValue.GetInt32():0;
            int nx=root.TryGetProperty("NativeX",out var nxValue)?nxValue.GetInt32():0;
            int ny=root.TryGetProperty("NativeY",out var nyValue)?nyValue.GetInt32():0;
            int natk=root.TryGetProperty("NativeAtk",out var atkValue)?atkValue.GetInt32():0;
            int ndef=root.TryGetProperty("NativeDef",out var defValue)?defValue.GetInt32():0;
            int nhit=root.TryGetProperty("NativeHitPct",out var hitValue)?hitValue.GetInt32():0;
            int ndodge=root.TryGetProperty("NativeDodgePct",out var dodgeValue)?dodgeValue.GetInt32():0;
            int ncrit=root.TryGetProperty("NativeCritPct",out var critValue)?critValue.GetInt32():0;
            int nblock=root.TryGetProperty("NativeBlockPct",out var blkValue)?blkValue.GetInt32():0;
            int ncombo=root.TryGetProperty("NativeComboPct",out var cmbValue)?cmbValue.GetInt32():0;
            int nqispd=root.TryGetProperty("NativeQiSpd",out var qiValue)?qiValue.GetInt32():0;
            bool aiTarget=root.TryGetProperty("AiTargetable",out var aiValue)&&aiValue.GetBoolean();
            logger.LogInfo($"MATERIALIZE ok=true reason=attached source={source} status={status} hp={hp} ep={ep} hpEpSource=BattleActorProp.GetProp");
            if(ver>=1)
                logger.LogInfo($"SUMMON W{ver} actor=-1 lvl={lvl} hp={hp}/{hpMax} ep={ep}/{epMax} atk={natk} def={ndef} hit={nhit}% dodge={ndodge}% crit={ncrit}% block={nblock}% combo={ncombo}% qispd={nqispd} traits={traits} equips={equips} skills={skills} pos=({nx},{ny}) aiTargetable={aiTarget}");
            return result;
        }
        catch(Exception e)
        {
            logger.LogError($"MATERIALIZE ok=false reason={e.GetBaseException().Message} source={source} hp=0 ep=0");
            throw;
        }
    }

    private static void MaterializeWithEvidence()
    {
        try
        {
            if(!requestedDuel)
                throw new InvalidOperationException("Current encounter is not the supported Host-started friendly duel; story/unsupported encounters cannot materialize Join");
            if(!GuestStarterLoadout.Valid(CandidateBattleIdentity.Loadout))
                throw new InvalidOperationException("Volunteer has no verified starter loadout; refusing zero-stat fallback");
            MaterializeReceived("host-hotkey");
        }
        catch(Exception e)
        {
            string map="unknown";
            try { using var doc=System.Text.Json.JsonDocument.Parse(CandidateBattleIdentity.Latest);map=doc.RootElement.GetProperty("map").GetInt32().ToString(); } catch { }
            logger.LogError($"BATTLE100 MATERIALIZE ok=false map={map} friendlyDuel={BattleManager.isFriendlyDuel} story={BattleManager.isStoryBattle} reason={e.GetBaseException().Message}");
        }
    }

    private static PropertyInfo remoteState, completedState, completedEncounter, completedRewards;
    private static bool uiUnavailable, uiHadState;
    private static long nextUiSample;
    private static void UpdateJoinPanel()
    {
        if (IsEncounterAuthority || uiUnavailable || Environment.TickCount64 < nextUiSample) return;
        nextUiSample = Environment.TickCount64 + 100;
        if (MirrorBattleController.MirrorActive)
        {
            if (uiHadState)
            {
                JoinBattlePanel.Dispose();
                uiHadState = false;
            }
            return;
        }
        try
        {
            remoteState ??= AccessTools.Property(runtime, "RemoteState");
            completedState ??= AccessTools.Property(runtime, "LastCompletedState");
            var encounter = CandidateBattleIdentity.RemoteInvitation;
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
        if (IsEncounterAuthority || encounter == Guid.Empty || encounter != CandidateBattleIdentity.RemoteInvitation || string.IsNullOrEmpty(ticket)) return false;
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
        try
        {
            if(!requestedDuel)
                throw new InvalidOperationException("Current encounter is not a Host-started supported friendly duel");
            if(!GuestStarterLoadout.Valid(CandidateBattleIdentity.Loadout))
                throw new InvalidOperationException("No authenticated starter loadout is available; zero-stat fallback is disabled");
            return MaterializeReceived("host-api");
        }
        catch(Exception e)
        {
            string map="unknown";
            try { using var doc=System.Text.Json.JsonDocument.Parse(CandidateBattleIdentity.Latest);map=doc.RootElement.GetProperty("map").GetInt32().ToString(); } catch { }
            logger.LogError($"BATTLE100 MATERIALIZE ok=false map={map} friendlyDuel={BattleManager.isFriendlyDuel} story={BattleManager.isStoryBattle} reason={e.GetBaseException().Message}");
            throw;
        }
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
        MirrorBattleController.Shutdown();
        JoinBattlePanel.Dispose();
        hooks?.UnpatchSelf();
        return true;
    }
}
