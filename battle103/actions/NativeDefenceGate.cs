using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Battle;
using HerosAdventureCoop.Net;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop.QA;

// Explicitly armed disposable-QA experiment. No production plugin loads these patches.
// Host retains all ordinary controls during its own turn. The sole remotely allowed
// action during the proven temporary actor's manual turn is the stock Wait/Rest widget.
internal static class NativeDefenceGate
{
    private static DefenceChannel authorityChannel, guestChannel;
    internal static string DonorProof => authorityChannel?.DonorProof;
    private static NativeDefenceWitness witness;
    private static Harmony patches;
    private static bool host, scoped, sawCast, currentReady, spent, hostAutoChecked;
    private static int thread, nativeRequests;
    private static long activation;
    private static int movesThisActivation;
    private const int MaxMovesPerActivation = 64;
    private static string selected, observedState, offeredChoices, optionsFailure;
    private static long sampledAt;
    private static int moveX, moveY, startX, startY, targetId, targetHp, damageEvents, damageAfter, skill;
    private static IntPtr targetPtr;
    private static int epBefore,epAfter,nativeCost,skillLevel;
    private static long castSkillPointer,castSkillOwner;
    private static bool sawMove;
    private static Guid encounterAtDispatch;
    private static readonly List<object> history = new();
    private static string proofDigest, error, handler;
    private static BattleActorActionType? actualType;
    private const string WidgetName = "BattleExit_Wait";
    private static DefenceBinding? binding;
    private static readonly Dictionary<string,int> suppressed = new();
    private static readonly List<string> trace = new();
    private static ManualLogSource logger;
    private static string lastReadHeld, lastOfferLogged, lastJoinLogged, lastErrorLogged;
    private static bool remoteUiMasked;
    private static IntPtr maskedActionGroupPtr;
    private static float savedActionAlpha = 1f;
    private static bool savedActionInteractable = true, savedActionBlocksRaycasts = true;
    private static bool inFrameZeroTick;
    private const int MaxOfferWireChars = 750;
    private static void Record(string value)
    {
        if (trace.Count < 64) trace.Add(DateTime.UtcNow.ToString("O") + " " + value);
    }

    private static CoopNetworkSettings activeNet;
    internal static void Start(bool isHost, int positionPort, string token, ManualLogSource log = null, CoopNetworkSettings net = null)
    {
        if (authorityChannel != null || guestChannel != null) return;
        logger = log;
        activeNet = net;
        lastReadHeld = lastOfferLogged = lastJoinLogged = null;
        var role = isHost ? "Host" : "Join";
        bool lan = net?.AllowNonLoopback == true;
        if (!lan)
        {
            bool external = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0);
            bool matchingRole = Environment.UserName == "Hero" + role &&
                string.Equals(Paths.GameRootPath, @"C:\HeroDual\" + role, StringComparison.OrdinalIgnoreCase);
            bool desktopScope = matchingRole &&
                string.Equals(Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE"), "1", StringComparison.Ordinal);
            bool sandboxScope = Directory.Exists(@"C:\Users\WDAGUtilityAccount");
            if (!matchingRole || (!desktopScope && (external || !sandboxScope)))
                throw new InvalidOperationException("Offline disposable game and matching standard test role required");
        }
        host = isHost;
        thread = Environment.CurrentManagedThreadId;
        int authPort = checked(positionPort + (host ? 5 : 7));
        int guestPort = checked(positionPort + (host ? 7 : 5));
        string targetIp = lan ? net.HostAddress : "127.0.0.1";
        authorityChannel = new DefenceChannel(true, targetIp, authPort, token, net);
        guestChannel = new DefenceChannel(false, targetIp, guestPort, token, net);
        try
        {
            patches = new Harmony("local.herosadventure.qa.temp.defence");
            foreach (var method in new[] {"OnMoveButton","OnWaitButton","OnRestButton","OnUseItemButton",
                "OnUseItemConfirmed","OnHidWepButton","OnHidWepConfirm","OnFocusButton","OnSpeedEnhanceButton",
                "OnAssistButton","OnHealButton","OnBreathButton","OnPoisonButton","OnAntidoteButton",
                "OnInternalKungfuSelectButton","OnInternalKungfuSelectConfirm","OnUniqueKungfuSelectButton",
                "OnUniqueKungfuSelectConfirm","OnRetreatCommand","OnSurrenderButton","InstantSurrender"})
                Patch(typeof(BattleControl),method,nameof(Ordinary));
            Patch(typeof(BattleControl),"OnSelectKungfu",nameof(SelectSkill));
            Patch(typeof(BattleControl),"SetAutoBattle",nameof(AutoMode));
            Patch(typeof(BattleControl),"OnDefenceButton",nameof(Ordinary));
            Patch(typeof(BattleManager),"InstantSurrender",nameof(Ordinary));
            Patch(typeof(BattleManager),"MoveActiveActorTo",nameof(Move));
            Patch(typeof(BattleActor),"Damage",nameof(Damage),true);
            Patch(typeof(BattleManager),"CastActionForActiveActor",nameof(Cast));
            Patch(typeof(BattleManager),"CreateActionFromCastData",nameof(EventCreated),true);
            // v33: Clear remote Guest (-1) range tiles visually as postfixes (never skipping BattleControl internal setup)
            // and push frame-0 GATE OFFER on turn start without re-entering Dispatch.
            Patch(typeof(BattleControl),"ShowMoveAreaMark",nameof(ClearRemoteMoveMarks),true);
            Patch(typeof(BattleView),"CreateMoveTileMarks",nameof(ClearRemoteMoveMarks),true);
            Patch(typeof(BattleControl),"OnBattleActiveActorReady",nameof(OnActorTurnReady),true);
            Patch(typeof(BattleControl),"ChangeState",nameof(OnControlStateChanged),true);
            NativeSummonTrial.TrialStage = Stage;
            Record($"armed {role} authPort={authPort} guestPort={guestPort}");
        }
        catch
        {
            patches?.UnpatchSelf();
            authorityChannel?.Dispose();
            authorityChannel = null;
            guestChannel?.Dispose();
            guestChannel = null;
            throw;
        }
    }

    private static void Patch(Type type, string method, string callback, bool after=false)
    {
        var original=AccessTools.DeclaredMethod(type, method) ?? throw new MissingMethodException(type.FullName,method);
        var hook=new HarmonyMethod(typeof(NativeDefenceGate),callback);
        patches.Patch(original, prefix: after ? null : hook, postfix: after ? hook : null);
    }

    private static void Stage(string stage, GameCharacterInstance c, BattleActor a)
    {
        if (Environment.CurrentManagedThreadId != thread || MirrorBattleController.MirrorActive || spent) throw new InvalidOperationException("Expired native binding");
        bool ok;
        switch(stage)
        {
            case "Before":
                if (witness != null && witness.BindingLive) throw new InvalidOperationException("Second materialization prohibited");
                witness = NativeDefenceWitness.BeforeCreation();
                ok = witness != null;
                break;
            case "Detached": ok = witness?.IdentifyDetached(c) == true; break;
            case "Bound": ok = witness?.Bind(a) == true; break;
            default: throw new InvalidOperationException("Unknown materialization stage");
        }
        if (!ok)
        {
            var detail = NativeDefenceWitness.LastFailure ?? "unknown";
            Record(stage + "=false (" + detail + ")");
            throw new InvalidOperationException("Rejected native binding stage " + stage + ": " + detail);
        }
        Record(stage + "=true");
    }

    private static bool Owned() =>
        MirrorVisualMaskPolicy.ShouldMaskAuthorityMoveMarks(MirrorBattleController.Guarded, witness?.IsManualOwnedTurn() == true);
    private static void ClearRemoteMoveMarks()
    {
        if (!Owned()) return;
        try { BattleView.Instance?.ClearMoveTileMarks(); } catch { }
        try { MapColorMark.Instance?.Clear((MapColorMark.EM_MARK_LAYER)0); } catch { }
    }

    private static void SyncRemoteTurnVisualMask(bool shouldHide)
    {
        try
        {
            if (shouldHide)
            {
                try { BattleView.Instance?.ClearMoveTileMarks(); } catch { }
                try { MapColorMark.Instance?.Clear((MapColorMark.EM_MARK_LAYER)0); } catch { }
                if (!remoteUiMasked && BattleUI.HasInstance() && BattleUI.Instance != null)
                {
                    var grp = BattleUI.Instance.actionGroup;
                    if (grp != null)
                    {
                        savedActionAlpha = grp.alpha;
                        savedActionInteractable = grp.interactable;
                        savedActionBlocksRaycasts = grp.blocksRaycasts;
                        maskedActionGroupPtr = grp.Pointer;
                        // Hide visually and block local mouse raycasts ONLY; keep interactable untouched so
                        // native button.OnClick() / BattleControl dispatch never sees a disabled CanvasGroup.
                        grp.alpha = 0f;
                        grp.blocksRaycasts = false;
                        remoteUiMasked = true;
                    }
                }
            }
            else if (remoteUiMasked)
            {
                remoteUiMasked = false;
                maskedActionGroupPtr = IntPtr.Zero;
                if (BattleUI.HasInstance() && BattleUI.Instance != null)
                {
                    var grp = BattleUI.Instance.actionGroup;
                    if (grp != null)
                    {
                        grp.alpha = savedActionAlpha;
                        grp.interactable = savedActionInteractable;
                        grp.blocksRaycasts = savedActionBlocksRaycasts;
                    }
                }
            }
        }
        catch { }
    }

    private static void OnActorTurnReady()
    {
        if (inFrameZeroTick || scoped || spent || Environment.CurrentManagedThreadId != thread) return;
        bool owned = Owned();
        SyncRemoteTurnVisualMask(owned);
        if (!owned) return;
        observedState = null;
        sampledAt = 0;
        RequestImmediateProbeSample();
        inFrameZeroTick = true;
        try { Tick(); } finally { inFrameZeroTick = false; }
    }

    private static void OnControlStateChanged(BattleControl.ActorControlState __0)
    {
        if (inFrameZeroTick || scoped || spent || Environment.CurrentManagedThreadId != thread) return;
        bool owned = Owned();
        SyncRemoteTurnVisualMask(owned);
        if (!owned || ((int)__0 != 0 && (int)__0 != 1)) return;
        observedState = null;
        sampledAt = 0;
        RequestImmediateProbeSample();
        inFrameZeroTick = true;
        try { Tick(); } finally { inFrameZeroTick = false; }
    }
    private static bool AutoMode(SettingManager.AutoBattleStage __0)
    {
        if (MirrorBattleController.MirrorActive) return true;
        // Global auto selected on Authority's turn also commands the guest on later turns.
        return __0 == SettingManager.AutoBattleStage.Manual || witness?.BindingLive != true || Deny("SetAutoBattle");
    }
    private static bool Deny(string name)
    {
        suppressed.TryGetValue(name, out int count);
        suppressed[name] = count + 1;
        if (count == 0) Record("suppressed " + name);
        return false;
    }
    private static bool Ordinary(MethodBase __originalMethod)
    {
        if (!Owned()) return true;
        var name=__originalMethod.Name;
        if (scoped && selected=="wait" && !sawCast && handler == null && (name == "OnWaitButton" || name == "OnRestButton"))
        {
            handler=name;
            Record("stock widget entered " + name);
            return true;
        }
        return Deny(name);
    }
    private static bool SelectSkill(KungfuInstance __0)
    {
        return !Owned() || (scoped && !sawCast && selected?.StartsWith("attack:",StringComparison.Ordinal)==true &&
            __0?.TempleteUid==NativeCombatChoice.RequestedSkill(selected) &&
            NativeCombatChoice.AllowsSelection(witness.BoundActor,__0)) || Deny("OnSelectKungfu");
    }
    private static bool Move(UnityEngine.Vector3Int __0)
    {
        if(!Owned())return true;
        if(!scoped || sawMove || selected==null || !selected.StartsWith("move:",StringComparison.Ordinal) ||
            __0.x!=moveX || __0.y!=moveY)return Deny("MoveActiveActorTo");
        sawMove=true;return true;
    }
    private static void Damage(BattleActor __instance,int __0,BattleActor __1)
    {
        if(MirrorBattleController.MirrorActive || !spent || !sawCast || targetPtr==IntPtr.Zero || __0<=0 ||
            __instance?.Pointer!=targetPtr || __1?.Pointer.ToInt64()!=witness?.BoundActorPointer ||
            encounterAtDispatch!=CandidateBattleIdentity.Native)return;
        damageEvents++;
        damageAfter=__instance.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp);
        epAfter=__1.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep);
    }
    private static bool Cast(KungfuActionCastData __0)
    {
        if (!Owned()) return true;
        bool valid=selected=="wait" ? handler!=null && NativeDefenceWitness.IsStockWaitOrRest(__0) :
            selected!=null && selected.StartsWith("attack:",StringComparison.Ordinal) && NativeCombatChoice.AllowsCast(witness.BoundActor,selected,__0);
        if (!scoped || sawCast || !valid)
            return Deny("CastActionForActiveActor");
        actualType = __0.battleActorActionType;
        if(__0.kungfuInstance!=null)
        {
            var k=__0.kungfuInstance;
            skill=k.TempleteUid;skillLevel=k.Level;nativeCost=k.GetRealEpCost();
            castSkillPointer=k.Pointer.ToInt64();castSkillOwner=k.GameCharacterInstance?.Pointer.ToInt64() ?? 0;
            if(nativeCost<0 || nativeCost>epBefore)return Deny("GetRealEpCost");
        }
        sawCast = true;
        Record("authenticated native cast " + actualType);
        return true;
    }
    private static void EventCreated(ActorActionBattleFieldEvent __result)
    {
        if (!MirrorBattleController.MirrorActive && scoped && sawCast && actualType.HasValue && (selected=="wait" ? witness?.ObserveWidgetEvent(__result,actualType.Value)==true :
            witness?.ObserveSkillEvent(__result,selected)==true))
            Record("native " + actualType + " event " + witness.CommittedEvent);
    }

    private static Button VisibleRest()
    {
        // The stock HUD exposes this command as an ordinary UGUI Button.
        var buttons=UnityEngine.Object.FindObjectsOfType<Button>();
        Button match=null;
        foreach(var button in buttons)
        {
            if(!button || button.name != WidgetName || !button.isActiveAndEnabled ||
                !button.gameObject.activeInHierarchy || !button.IsInteractable() || button.onClick==null) continue;
            var canvas=button.GetComponentInParent<Canvas>();
            if(!canvas || !canvas.isActiveAndEnabled) continue;
            bool clickable=true;
            for(var t=button.transform; t; t=t.parent)
            {
                var group=t.GetComponent<CanvasGroup>();
                if(!group || !group.enabled) continue;
                if(remoteUiMasked && group.Pointer==maskedActionGroupPtr) continue;
                if(!group.interactable || !group.blocksRaycasts || group.alpha<=0.01f){clickable=false;break;}
                if(group.ignoreParentGroups) break;
            }
            if(!clickable) continue;
            if(match) return null;
            match=button;
        }
        if(!match) return null;
        // Cross-check a second independently observed stock element on the same battle HUD.
        var root=match.GetComponentInParent<Canvas>().rootCanvas;
        foreach(var other in buttons)
        {
            if(!other || other.name!="BattleExit_Surrender" || !other.isActiveAndEnabled || !other.gameObject.activeInHierarchy) continue;
            var otherCanvas=other.GetComponentInParent<Canvas>();
            if(root && otherCanvas && otherCanvas.rootCanvas && otherCanvas.rootCanvas.Pointer==root.Pointer) return match;
        }
        if(CandidateEncounter.Normal && root)
        {
            foreach(var ui in UnityEngine.Object.FindObjectsOfType<BattleUI>())
            {
                if(!ui || !ui.isActiveAndEnabled) continue;
                var uiCanvas=ui.GetComponentInParent<Canvas>();
                if(uiCanvas && uiCanvas.rootCanvas && uiCanvas.rootCanvas.Pointer==root.Pointer) return match;
            }
        }
        return null;
    }

    private static void LogReadHeld(string reason)
    {
        if(reason==lastReadHeld)return;
        lastReadHeld=reason;
        Record("read-held "+reason);
        logger?.LogWarning("GATE READ HELD reason="+reason);
    }

    private static DefenceBinding? Read(bool fresh=false)
    {
        if (!Owned()) { currentReady=false; observedState=null; binding=null; lastReadHeld=null; return null; }
        if (!currentReady) { currentReady=true; activation=checked(activation+1); movesThisActivation=0; lastReadHeld=null; }
        var state=CandidateBattleIdentity.Latest;
        if(!fresh && state==observedState && Environment.TickCount64-sampledAt<30)return binding;
        observedState=state; sampledAt=Environment.TickCount64; binding=null;
        if(!witness.ObserveBoundTurn())
        {
            LogReadHeld("observe-bound-turn:"+(NativeDefenceWitness.LastFailure ?? "unknown"));
            return null;
        }
        if(!witness.MatchesSample(state))
        {
            LogReadHeld("sample-mismatch stateLen="+(state?.Length ?? 0));
            return null;
        }
        var attacks = new List<string>();
        var moves = new List<string>();
        bool hasRest=VisibleRest()!=null;
        string[] nativeOptions;
        try{nativeOptions=NativeCombatChoice.Options(witness.BoundActor);optionsFailure=null;}
        catch(Exception e){
            var reason=e.GetBaseException().Message;
            if(reason!=optionsFailure)Record("native move/attack options unavailable: "+reason);
            optionsFailure=reason;nativeOptions=Array.Empty<string>();
        }
        foreach(var choice in nativeOptions)
        {
            if(!BattleChoices.Valid(choice))throw new InvalidOperationException("Malformed native option");
            if(choice.StartsWith("move:",StringComparison.Ordinal))
            {
                if(movesThisActivation<MaxMovesPerActivation) moves.Add(choice);
            }
            else if(choice.StartsWith("attack:",StringComparison.Ordinal))
            {
                attacks.Add(choice);
            }
        }
        offeredChoices=BattleChoices.PackOffer(hasRest,attacks,moves,64,Math.Min(MaxOfferWireChars,700));
        if(!BattleChoices.ValidSet(offeredChoices))
        {
            LogReadHeld($"no-valid-choices rest={hasRest} nativeCount={nativeOptions.Length} optionsFailure={optionsFailure ?? "none"}");
            return null;
        }
        lastReadHeld=null;
        string offerKey=activation+"|"+offeredChoices;
        if(offerKey!=lastOfferLogged)
        {
            lastOfferLogged=offerKey;
            logger?.LogInfo($"GATE OFFER activation={activation} choices={offeredChoices}");
        }
        proofDigest = BoundTurnSample.BoardDigest(state);
        return binding=new DefenceBinding(1,2,activation,proofDigest,true,true,offeredChoices);
    }
    private static bool Legal(DefenceBinding offered,string choice) => Environment.CurrentManagedThreadId==thread &&
        Read(true)==offered && BattleChoices.Contains(offered.Choices,choice) && witness.ObserveBoundTurn(true);
    private static void Dispatch(DefenceBinding offered,string choice)
    {
        if (!Legal(offered,choice))throw new InvalidOperationException("Native command offer expired");
        if(history.Count>=256)throw new InvalidOperationException("Encounter command bound reached");
        witness.BeginChoice();
        selected=choice; handler=null;actualType=null;sawMove=sawCast=false;damageEvents=0;targetId=targetHp=damageAfter=skill=0;targetPtr=IntPtr.Zero;
        castSkillPointer=castSkillOwner=0;skillLevel=nativeCost=0;epBefore=epAfter=witness.BoundActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep);
        startX=witness.BoundActor.actorPositionInt.x;startY=witness.BoundActor.actorPositionInt.y;
        encounterAtDispatch=CandidateBattleIdentity.Native;
        if(choice.StartsWith("move:",StringComparison.Ordinal)){
            var f=choice.Split(':'); moveX=int.Parse(f[1],System.Globalization.CultureInfo.InvariantCulture);
            moveY=int.Parse(f[2],System.Globalization.CultureInfo.InvariantCulture);
        }
        if(choice.StartsWith("attack:",StringComparison.Ordinal)){
            var parts=choice.Split(':');
            if(parts.Length is not (2 or 3) ||
               !int.TryParse(parts[1],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int requestedTarget) ||
               requestedTarget<=0)
                throw new InvalidOperationException("Malformed native target");
            var enemy=witness.EnemyActorFor(requestedTarget);
            if(enemy==null || choice!=NativeCombatChoice.Attack(witness.BoundActor,enemy,NativeCombatChoice.RequestedSkill(choice)))throw new InvalidOperationException("Native target changed");
            targetPtr=enemy.Pointer;targetId=enemy.info.characterInstance.InstanceId;
            targetHp=damageAfter=enemy.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp);
        }
        spent=true;scoped=true;dispatchTick=Environment.TickCount64;
        logger?.LogInfo($"GATE DISPATCH choice={choice} ticket={authorityChannel.Ticket}");
        try{
            nativeRequests++;
            if(choice=="wait"){
                var b=VisibleRest();if(!b)throw new InvalidOperationException("Stock button unavailable");
                b.onClick.Invoke();
            }else NativeCombatChoice.Dispatch(witness.BoundActor,choice);
            if(!(sawMove || sawCast))throw new InvalidOperationException("Native command did not enter the expected commit point");
        }finally{scoped=false; RequestImmediateProbeSample();}
    }
    private static MethodInfo probeImmediateMethod;
    private static bool probeImmediateResolved;
    private static void RequestImmediateProbeSample()
    {
        try
        {
            if (!probeImmediateResolved)
            {
                probeImmediateResolved = true;
                var diagAsm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "HerosAdventureCoop.Diagnostics");
                probeImmediateMethod = diagAsm?.GetType("HerosAdventureCoop.BattleProbe", false)?
                    .GetMethod("RequestImmediateSample", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            }
            probeImmediateMethod?.Invoke(null, null);
        }
        catch { }
    }
    private static bool Confirm(DefenceBinding p,string choice)
    {
        if(!spent || choice!=selected)return false;
        bool move=choice.StartsWith("move:",StringComparison.Ordinal);
        if(move ? !(sawMove && witness.MovedTo(moveX,moveY)) : !(sawCast && witness.HandoffOrTerminal()))return false;
        if(move)movesThisActivation++;
        var current=witness.BoundActor;
        if(current?.battleActorProp!=null) epAfter=current.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep);
        history.Add(new {Encounter=encounterAtDispatch,Ticket=authorityChannel.Ticket,Revision=authorityChannel.Revision,Activation=p.Activation,
            Actor=-1,Choice=choice,FromX=startX,FromY=startY,ToX=move?moveX:startX,ToY=move?moveY:startY,Skill=skill,Target=targetId,
            HPBefore=targetHp,HPAfter=damageAfter,DamageEvents=damageEvents,Event=witness.CommittedEvent,
            SkillLevel=skillLevel, NativeEpCost=nativeCost, EPBefore=epBefore, EPAfter=epAfter,
            CastSkillPointer=castSkillPointer,CastSkillOwner=castSkillOwner});
        logger?.LogInfo($"GATE CONFIRM choice={choice} ticket={authorityChannel.Ticket}");
        spent=false; observedState=null;
        if(move) RequestImmediateProbeSample();
        return true;
    }
    private static long dispatchTick;
    private const long DispatchTimeoutMs = 2500;

    private static void ResetEncounterState()
    {
        SyncRemoteTurnVisualMask(false);
        witness = null;
        binding = null;
        observedState = null;
        spent = false;
        scoped = false;
        sawCast = false;
        sawMove = false;
        dispatchTick = 0;
        currentReady = false;
        movesThisActivation = 0;
        lastReadHeld = null;
        lastOfferLogged = null;
        error = null;
        lastErrorLogged = null;
    }

    internal static void Tick()
    {
        if(authorityChannel==null || guestChannel==null || Environment.CurrentManagedThreadId!=thread)return;
        try{
            SyncRemoteTurnVisualMask(Owned());
            var remoteInv=CandidateBattleIdentity.RemoteInvitation;
            var nativeId=MirrorBattleController.MirrorActive ? Guid.Empty : CandidateBattleIdentity.Native;
            // Only keep the completed Authority encounter alive across the exact completion frame
            // while an in-flight command is still Applying; otherwise release immediately so Guest can run.
            if(nativeId==Guid.Empty && remoteInv==Guid.Empty &&
               authorityChannel.Encounter!=Guid.Empty &&
               authorityChannel.State==DefenceState.Applying &&
               CandidateBattleIdentity.Completed==authorityChannel.Encounter)
                nativeId=authorityChannel.Encounter;

            if(nativeId==Guid.Empty && authorityChannel.Encounter==Guid.Empty && remoteInv==Guid.Empty && !MirrorBattleController.MirrorActive)
            {
                if(error!=null || witness!=null || spent || volunteeredEncounter!=Guid.Empty)
                {
                    ResetEncounterState();
                    volunteeredEncounter=Guid.Empty;
                    lastJoinLogged=null;
                }
            }
            if(remoteInv==Guid.Empty && !MirrorBattleController.MirrorActive && volunteeredEncounter!=Guid.Empty)
                volunteeredEncounter=Guid.Empty;

            if(error!=null)
            {
                if(lastErrorLogged!=error)
                {
                    lastErrorLogged=error;
                    logger?.LogWarning("GATE ERROR suppressed-tick error="+error);
                }
                if(authorityChannel.Encounter!=Guid.Empty) authorityChannel.TickHold();
            }
            else
            {
                // v40: Watchdog recovery if a dispatched wait/move/attack fails to confirm within 2.5s
                // (e.g., high-speed actor loops back to -1 or native Rest button didn't hand off turn),
                // preventing permanent spent==true / DefenceState.Applying turn deadlock.
                long timeoutLimit = activeNet?.AllowNonLoopback == true ? 3500L : DispatchTimeoutMs;
                if (spent && dispatchTick > 0 && Environment.TickCount64 - dispatchTick >= timeoutLimit &&
                    authorityChannel.State == DefenceState.Applying)
                {
                    long elapsed = Environment.TickCount64 - dispatchTick;
                    logger?.LogWarning($"GATE DISPATCH TIMEOUT recovered choice={selected ?? "none"} elapsedMs={elapsed} ticket={authorityChannel.Ticket}");
                    Record($"dispatch-timeout-recovered {selected ?? "none"} {elapsed}ms");
                    spent = false;
                    scoped = false;
                    sawCast = false;
                    sawMove = false;
                    dispatchTick = 0;
                    observedState = null;
                    authorityChannel.RecoverTimeout();
                    RequestImmediateProbeSample();
                }

                // v34: Do not evaluate Read() while spent==true (Applying an in-flight move/cast)
                // because BattleControl.CouldInteractive() is naturally false mid-walk and HostTick
                // only polls Confirm() in Applying state anyway.
                var proof=(nativeId!=Guid.Empty && !spent) ? Read() : null;
                authorityChannel.HostTick(nativeId,proof,Legal,Dispatch,Confirm);
            }

            var guestId=nativeId==Guid.Empty ? volunteeredEncounter : Guid.Empty;
            guestChannel.JoinTick(guestId,LearnedDonor.LocalProof);
            string joinKey=$"{guestChannel.State}|{guestId:N}|{guestChannel.Options ?? "none"}";
            if(joinKey!=lastJoinLogged && (guestId!=Guid.Empty || guestChannel.State!=DefenceState.Inactive))
            {
                lastJoinLogged=joinKey;
                logger?.LogInfo($"GATE JOIN state={guestChannel.State} volunteered={guestId:N} options={guestChannel.Options ?? "none"}");
            }
        }catch(Exception e){
            error=e.GetBaseException().Message; Record("held "+error);
            logger?.LogError("GATE HELD error="+error);
            if(authorityChannel.Encounter!=Guid.Empty) authorityChannel.Freeze();
        }
    }
    private static Guid volunteeredEncounter;
    internal static void Volunteer()
    {
        var inv=CandidateBattleIdentity.RemoteInvitation;
        if(guestChannel==null || (!MirrorBattleController.MirrorActive && CandidateBattleIdentity.Native!=Guid.Empty) || inv==Guid.Empty)
            throw new InvalidOperationException("Observe the current fight before volunteering");
        volunteeredEncounter=inv;
        LearnedDonor.Capture(volunteeredEncounter);
    }
    internal static void EnsureVolunteered(Guid id)
    {
        if(guestChannel==null || (!MirrorBattleController.MirrorActive && CandidateBattleIdentity.Native!=Guid.Empty) || id==Guid.Empty || volunteeredEncounter==id) return;
        volunteeredEncounter=id;
        LearnedDonor.Capture(volunteeredEncounter);
    }
    internal static bool Request(Guid id,string ticket,string choice) => error==null && guestChannel!=null &&
        (MirrorBattleController.MirrorActive || CandidateBattleIdentity.Native==Guid.Empty) &&
        volunteeredEncounter==id && id==CandidateBattleIdentity.RemoteInvitation &&
        (LearnedDonor.LocalProof==null || !(choice?.StartsWith("attack:",StringComparison.Ordinal)==true && choice.Split(':').Length==3) ||
         LearnedDonor.StillOwns(id)) && guestChannel.Request(id,ticket,choice);
    internal static bool Request()=>guestChannel!=null && Request(volunteeredEncounter,guestChannel.Ticket,"wait");
    internal static bool Stop()
    {
        if (authorityChannel == null && guestChannel == null) return true;
        if (Environment.CurrentManagedThreadId != thread || witness?.BindingLive == true) return false;
        SyncRemoteTurnVisualMask(false);
        if (NativeSummonTrial.TrialStage == Stage) NativeSummonTrial.TrialStage = null;
        patches?.UnpatchSelf();
        patches = null;
        authorityChannel?.Dispose();
        authorityChannel = null;
        guestChannel?.Dispose();
        guestChannel = null;
        witness = null;
        binding = null;
        volunteeredEncounter = Guid.Empty;
        return true;
    }

    internal static string TestHostInputs()
    {
        if (spent || authorityChannel?.State != DefenceState.Offered || !Owned() || Read() == null)
            throw new InvalidOperationException("A bound manual Join turn and live offer are required");
        void Blocked(string name, Action button)
        {
            suppressed.TryGetValue(name,out int before);
            button();
            if (!suppressed.TryGetValue(name,out int after) || after != before+1 || !Owned() || !witness.ObserveBoundTurn())
                throw new InvalidOperationException("Native command was not intercepted: " + name);
        }
        var control = BattleControl.instance;
        Blocked("OnRestButton", control.OnRestButton);
        Blocked("OnMoveButton", control.OnMoveButton);
        Blocked("OnWaitButton", control.OnWaitButton);
        return Evidence();
    }
    internal static string TestHostAuto()
    {
        if (hostAutoChecked || witness?.ManualHostTurn()!=true)
            throw new InvalidOperationException("Expected bound volunteer and manual native Host turn");
        var control=BattleControl.instance;
        suppressed.TryGetValue("SetAutoBattle",out int before);
        foreach(var mode in new[] {SettingManager.AutoBattleStage.Automatic,SettingManager.AutoBattleStage.TeammateAuto})
        {
            control.SetAutoBattle(mode);
            if (!witness.ManualHostTurn() || !suppressed.TryGetValue("SetAutoBattle",out int count) || count!=++before)
                throw new InvalidOperationException("Global auto ownership check failed for " + mode);
        }
        hostAutoChecked=true;
        Record("global Automatic and TeammateAuto rejected on native Host turn; native Manual and original actor retained");
        return Evidence();
    }
    internal static string Evidence()
    {
        bool isAuth = !MirrorBattleController.MirrorActive && authorityChannel != null &&
            (CandidateBattleIdentity.Native != Guid.Empty || authorityChannel.Encounter != Guid.Empty);
        var ch = isAuth ? authorityChannel : guestChannel;
        return JsonSerializer.Serialize(new { Host = isAuth, DonorProof=isAuth?DonorProof:LearnedDonor.LocalProof, State = ch?.State.ToString(),
            Encounter = ch?.Encounter, Revision = ch?.Revision, Ticket = ch?.Ticket, Activation = activation,
            Bound = witness?.BoundActorPointer ?? 0, Event = witness?.CommittedEvent ?? 0, NativeRequests = nativeRequests,
            Options = ch?.State==DefenceState.Offered ? ch.Options?.Split(',') : Array.Empty<string>(), Choice=ch?.Choice, LastConfirmed=ch?.LastConfirmed, History=history, OptionsFailure=optionsFailure, Widget = selected=="wait" ? WidgetName : null, Handler = handler, Action = actualType?.ToString(), NativeActionType = (int?)actualType, NativeSkill=skill==0?(int?)null:skill,
            HostAutoChecked = hostAutoChecked, SawCast = sawCast, Error = error, Suppressed = suppressed, Trace = trace });
    }
}
