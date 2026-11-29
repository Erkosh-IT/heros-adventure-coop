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
using HarmonyLib;
using HerosAdventureCoop.Battle;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop.QA;

// Explicitly armed disposable-QA experiment. No production plugin loads these patches.
// Host retains all ordinary controls during its own turn. The sole remotely allowed
// action during the proven temporary actor's manual turn is the stock Wait/Rest widget.
internal static class NativeDefenceGate
{
    private static DefenceChannel channel;
    internal static string DonorProof => channel?.DonorProof;
    private static NativeDefenceWitness witness;
    private static Harmony patches;
    private static bool host, scoped, sawCast, currentReady, spent, hostAutoChecked;
    private static int thread, nativeRequests;
    private static long activation, lastMovedActivation;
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
    private static void Record(string value)
    {
        if (trace.Count < 64) trace.Add(DateTime.UtcNow.ToString("O") + " " + value);
    }

    internal static void Start(bool isHost, int positionPort, string token)
    {
        if (channel != null) return;
        var role = isHost ? "Host" : "Join";
        bool external = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
            n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0);
        if (external || Environment.UserName != "Hero" + role || !Directory.Exists(@"C:\Users\WDAGUtilityAccount") ||
            !string.Equals(Paths.GameRootPath, @"C:\HeroDual\" + role, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Offline disposable game and matching standard test role required");
        host = isHost;
        thread = Environment.CurrentManagedThreadId;
        channel = new DefenceChannel(host, "127.0.0.1", checked(positionPort + 5), token);
        if (!host) { Record("armed Join"); return; }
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
            NativeSummonTrial.TrialStage = Stage;
            Record("armed Host");
        }
        catch
        {
            patches?.UnpatchSelf();
            channel.Dispose();
            channel = null;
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
        if (Environment.CurrentManagedThreadId != thread || !host || spent) throw new InvalidOperationException("Expired native binding");
        bool ok;
        switch(stage)
        {
            case "Before":
                if (witness != null) throw new InvalidOperationException("Second materialization prohibited");
                witness = NativeDefenceWitness.BeforeCreation();
                ok = witness != null;
                break;
            case "Detached": ok = witness?.IdentifyDetached(c) == true; break;
            case "Bound": ok = witness?.Bind(a) == true; break;
            default: throw new InvalidOperationException("Unknown materialization stage");
        }
        Record(stage + "=" + ok);
        if (!ok) throw new InvalidOperationException("Rejected native binding stage " + stage);
    }

    private static bool Owned() => witness?.IsManualOwnedTurn() == true;
    private static bool AutoMode(SettingManager.AutoBattleStage __0)
    {
        // Global auto selected on Host's turn also commands the guest on later turns.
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
        if(!host || !spent || !sawCast || targetPtr==IntPtr.Zero || __0<=0 ||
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
            castSkillPointer=k.Pointer.ToInt64();castSkillOwner=k.GameCharacterInstance.Pointer.ToInt64();
            if(nativeCost<0 || nativeCost>epBefore)return Deny("GetRealEpCost");
        }
        sawCast = true;
        Record("authenticated native cast " + actualType);
        return true;
    }
    private static void EventCreated(ActorActionBattleFieldEvent __result)
    {
        if (scoped && sawCast && actualType.HasValue && (selected=="wait" ? witness?.ObserveWidgetEvent(__result,actualType.Value)==true :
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
                if(!group.interactable || !group.blocksRaycasts || group.alpha<=0.01f){clickable=false;break;}
                if(group.ignoreParentGroups) break;
            }
            if(!clickable) continue;
            if(match) return null;
            match=button;
        }
        if(!match) return null;
        // Cross-check a second independently observed stock command on the same battle HUD.
        var root=match.GetComponentInParent<Canvas>().rootCanvas;
        foreach(var other in buttons)
        {
            if(!other || other.name!="BattleExit_Surrender" || !other.isActiveAndEnabled || !other.gameObject.activeInHierarchy) continue;
            var otherCanvas=other.GetComponentInParent<Canvas>();
            if(root && otherCanvas && otherCanvas.rootCanvas && otherCanvas.rootCanvas.Pointer==root.Pointer) return match;
        }
        return null;
    }

    private static DefenceBinding? Read(bool fresh=false)
    {
        if (!Owned()) { currentReady=false; observedState=null; binding=null; return null; }
        if (!currentReady) { currentReady=true; activation=checked(activation+1); }
        var state=CandidateBattleIdentity.Latest;
        if(!fresh && state==observedState && Environment.TickCount64-sampledAt<150)return binding;
        observedState=state; sampledAt=Environment.TickCount64; binding=null;
        if(!witness.ObserveBoundTurn() || !witness.MatchesSample(state))return null;
        var choices=new List<string>();
        if(VisibleRest())choices.Add("wait");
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
            if(lastMovedActivation==activation && choice.StartsWith("move:",StringComparison.Ordinal))continue;
            if(!choices.Contains(choice))choices.Add(choice);
        }
        offeredChoices=string.Join(",",choices);
        if(!BattleChoices.ValidSet(offeredChoices))return null;
        proofDigest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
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
            var enemy=witness.EnemyActor;
            if(enemy==null || choice!=NativeCombatChoice.Attack(enemy,NativeCombatChoice.RequestedSkill(choice)))throw new InvalidOperationException("Native target changed");
            targetPtr=enemy.Pointer;targetId=enemy.info.characterInstance.InstanceId;
            targetHp=damageAfter=enemy.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp);
        }
        spent=true;scoped=true;
        try{
            nativeRequests++;
            if(choice=="wait"){
                var b=VisibleRest();if(!b)throw new InvalidOperationException("Stock button unavailable");
                b.onClick.Invoke();
            }else NativeCombatChoice.Dispatch(witness.BoundActor,choice);
            if(!(sawMove || sawCast))throw new InvalidOperationException("Native command did not enter the expected commit point");
        }finally{scoped=false;}
    }
    private static bool Confirm(DefenceBinding p,string choice)
    {
        if(!spent || choice!=selected)return false;
        bool move=choice.StartsWith("move:",StringComparison.Ordinal);
        if(move ? !(sawMove && witness.MovedTo(moveX,moveY)) : !(sawCast && witness.HandoffOrTerminal()))return false;
        if(move)lastMovedActivation=p.Activation;
        var current=witness.BoundActor;
        if(current?.battleActorProp!=null) epAfter=current.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep);
        history.Add(new {Encounter=encounterAtDispatch,Ticket=channel.Ticket,Revision=channel.Revision,Activation=p.Activation,
            Actor=-1,Choice=choice,FromX=startX,FromY=startY,ToX=move?moveX:startX,ToY=move?moveY:startY,Skill=skill,Target=targetId,
            HPBefore=targetHp,HPAfter=damageAfter,DamageEvents=damageEvents,Event=witness.CommittedEvent,
            SkillLevel=skillLevel, NativeEpCost=nativeCost, EPBefore=epBefore, EPAfter=epAfter,
            CastSkillPointer=castSkillPointer,CastSkillOwner=castSkillOwner});
        spent=false; observedState=null;
        return true;
    }
    internal static void Tick()
    {
        if(channel==null || Environment.CurrentManagedThreadId!=thread)return;
        if(error!=null){if(host)channel.TickHold();return;}
        try{
            if(host){
                var id=CandidateBattleIdentity.Native;
                if(id==Guid.Empty && channel.Encounter!=Guid.Empty && CandidateBattleIdentity.Completed==channel.Encounter)
                    id=channel.Encounter;
                var proof=Read();
                channel.HostTick(id,proof,Legal,Dispatch,Confirm);
            }else channel.JoinTick(volunteeredEncounter,LearnedDonor.LocalProof);
        }catch(Exception e){
            error=e.GetBaseException().Message; Record("held "+error);
            if(host)channel.Freeze();
        }
    }
    private static Guid volunteeredEncounter;
    internal static void Volunteer()
    {
        if(host || channel==null || CandidateBattleIdentity.Invitation==Guid.Empty)
            throw new InvalidOperationException("Observe the current fight before volunteering");
        volunteeredEncounter=CandidateBattleIdentity.Invitation;
        LearnedDonor.Capture(volunteeredEncounter);
    }
    internal static bool Request(Guid id,string ticket,string choice) => !host && error==null && channel!=null &&
        volunteeredEncounter==id && id==CandidateBattleIdentity.Invitation &&
        (!(choice?.StartsWith("attack:",StringComparison.Ordinal)==true && NativeCombatChoice.RequestedSkill(choice)==LearnedDonor.SkillId) ||
         LearnedDonor.StillOwns(id)) && channel.Request(id,ticket,choice);
    internal static bool Request()=>channel!=null && Request(volunteeredEncounter,channel.Ticket,"wait");
    internal static bool Stop()
    {
        if (channel == null) return true;
        if (Environment.CurrentManagedThreadId != thread || witness?.BindingLive == true) return false;
        if (host && NativeSummonTrial.TrialStage == Stage) NativeSummonTrial.TrialStage = null;
        patches?.UnpatchSelf();
        patches = null;
        channel.Dispose();
        channel = null;
        witness = null;
        binding = null;
        volunteeredEncounter = Guid.Empty;
        return true;
    }

    internal static string TestHostInputs()
    {
        if (!host || spent || channel?.State != DefenceState.Offered || !Owned() || Read() == null)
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
        if (!host || hostAutoChecked || witness?.ManualHostTurn()!=true)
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
    internal static string Evidence() => JsonSerializer.Serialize(new { Host = host, DonorProof=host?DonorProof:LearnedDonor.LocalProof, State = channel?.State.ToString(),
        Encounter = channel?.Encounter, Revision = channel?.Revision, Ticket = channel?.Ticket, Activation = activation,
        Bound = witness?.BoundActorPointer ?? 0, Event = witness?.CommittedEvent ?? 0, NativeRequests = nativeRequests,
        Options = channel?.State==DefenceState.Offered ? channel.Options?.Split(',') : Array.Empty<string>(), Choice=channel?.Choice, LastConfirmed=channel?.LastConfirmed, History=history, OptionsFailure=optionsFailure, Widget = selected=="wait" ? WidgetName : null, Handler = handler, Action = actualType?.ToString(), NativeActionType = (int?)actualType, NativeSkill=skill==0?(int?)null:skill,
        HostAutoChecked = hostAutoChecked, SawCast = sawCast, Error = error, Suppressed = suppressed, Trace = trace });
}
