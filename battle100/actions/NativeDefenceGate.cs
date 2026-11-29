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
    private static NativeDefenceWitness witness;
    private static Harmony patches;
    private static bool host, scoped, sawCast, currentReady, spent, hostAutoChecked;
    private static int thread, nativeRequests;
    private static long activation;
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
                "OnUniqueKungfuSelectConfirm","OnSelectKungfu","OnRetreatCommand","OnSurrenderButton","InstantSurrender"})
                Patch(typeof(BattleControl),method,nameof(Ordinary));
            Patch(typeof(BattleControl),"SetAutoBattle",nameof(AutoMode));
            Patch(typeof(BattleControl),"OnDefenceButton",nameof(Ordinary));
            Patch(typeof(BattleManager),"InstantSurrender",nameof(Ordinary));
            Patch(typeof(BattleManager),"MoveActiveActorTo",nameof(Ordinary));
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
        if (scoped && !sawCast && handler == null && (name == "OnWaitButton" || name == "OnRestButton"))
        {
            handler=name;
            Record("stock widget entered " + name);
            return true;
        }
        return Deny(name);
    }
    private static bool Cast(KungfuActionCastData __0)
    {
        if (!Owned()) return true;
        if (!scoped || sawCast || handler == null || !NativeDefenceWitness.IsStockWaitOrRest(__0))
            return Deny("CastActionForActiveActor");
        actualType = __0.battleActorActionType;
        sawCast = true;
        Record("authenticated stock widget cast " + actualType);
        return true;
    }
    private static void EventCreated(ActorActionBattleFieldEvent __result)
    {
        if (scoped && sawCast && actualType.HasValue && witness?.ObserveWidgetEvent(__result,actualType.Value) == true)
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

    private static DefenceBinding? Read()
    {
        bool ready = witness?.ObserveBoundTurn() == true;
        if (!ready) { currentReady = false; binding = null; return null; }
        if (!currentReady) { currentReady = true; activation = checked(activation + 1); }
        var state = CandidateBattleIdentity.Latest;
        if (!witness.MatchesSample(state) || !VisibleRest()) { binding=null; return null; }
        proofDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
        // Role handles belong only to this encounter; native temporary IDs deliberately collide with save namespaces.
        binding = new DefenceBinding(1, 2, activation, proofDigest, true, true);
        return binding;
    }
    private static bool Legal(DefenceBinding offered) => !spent && Environment.CurrentManagedThreadId == thread &&
        Read() == offered && Owned() && witness.ObserveBoundTurn(verifyRegistry:true);
    private static void Dispatch(DefenceBinding offered)
    {
        if (!Legal(offered)) throw new InvalidOperationException("Native actor changed before Rest dispatch");
        var button=VisibleRest();
        if(!button) throw new InvalidOperationException("Stock Rest button became unavailable");
        spent=true;
        scoped=true;
        try
        {
            nativeRequests++;
            button.onClick.Invoke();
            if (!sawCast) throw new InvalidOperationException("Stock button did not submit the bound actor's native Rest");
        }
        finally { scoped=false; }
    }
    private static bool Confirm(DefenceBinding _) => spent && sawCast && witness.ObservedHandoff();

    internal static void Tick()
    {
        if (channel == null || error != null || Environment.CurrentManagedThreadId != thread) return;
        try
        {
            if (host) channel.HostTick(CandidateBattleIdentity.Native, spent ? null : Read(), Legal, Dispatch, Confirm);
            else channel.JoinTick(volunteeredEncounter);
        }
        catch(Exception e)
        {
            error=e.GetBaseException().Message;
            Record("held " + error);
            // Publish an already-reserved hold even when the native callback threw.
            if (host) channel.HostTick(CandidateBattleIdentity.Native,null,null,null,null);
        }
    }
    private static Guid volunteeredEncounter;
    internal static void Volunteer()
    {
        if (host || channel == null || CandidateBattleIdentity.Invitation == Guid.Empty)
            throw new InvalidOperationException("Arm Join and volunteer through the native observation channel first");
        volunteeredEncounter = CandidateBattleIdentity.Invitation;
    }
    internal static bool Request() => !host && error == null && channel != null &&
        volunteeredEncounter == CandidateBattleIdentity.Invitation && channel.RequestRest();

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
    internal static string Evidence() => JsonSerializer.Serialize(new { Host = host, State = channel?.State.ToString(),
        Encounter = channel?.Encounter, Revision = channel?.Revision, Ticket = channel?.Ticket, Activation = activation,
        Bound = witness?.BoundActorPointer ?? 0, Event = witness?.CommittedEvent ?? 0, NativeRequests = nativeRequests,
        Widget = WidgetName, Handler = handler, Action = actualType?.ToString(), NativeActionType = (int?)actualType, NativeSkill=(int?)null,
        HostAutoChecked = hostAutoChecked, SawCast = sawCast, Error = error, Suppressed = suppressed, Trace = trace });
}
