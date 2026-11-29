using System;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Net;
using UnityEngine;
using WuLin;
using WuLin.StateMachine;

namespace HerosAdventureCoop;

internal static class SharedForge
{
    private static ManualLogSource log;
    private static Harmony hooks;
    private static ForgeDoor target;
    private static DoorChannel channel;
    private static string lastEvent;

    internal static void Install(ManualLogSource logger, DoorChannel link)
    {
        log = logger;
        channel = link;
        target = new ForgeDoor(log);
        hooks = new Harmony("local.herosadventure.coop.sharedforge");
        try
        {
            var update = AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes);
            var stockOpen = AccessTools.DeclaredMethod(typeof(StartInteractiveWithObject), "InvokeAction",
                new[] { typeof(StateMachineDataContainer) });
            var load = AccessTools.DeclaredMethod(typeof(GameManager), "LoadMap",
                new[] { typeof(int), typeof(bool), typeof(bool) });
            var switchDoor = AccessTools.DeclaredMethod(typeof(MapManager), "DoorSwitch",
                new[] { typeof(InteractiveObject), typeof(bool), typeof(bool) });
            if (update == null || stockOpen == null || load == null || switchDoor == null)
                throw new MissingMethodException("Expected forge lifecycle signatures");
            var tick = new HarmonyMethod(typeof(SharedForge), nameof(Tick));
            tick.after = new[] { "local.herosadventure.coop.visual" };
            hooks.Patch(update, postfix: tick);
            hooks.Patch(stockOpen, prefix: new HarmonyMethod(typeof(SharedForge), nameof(BeforeStockAction)));
            hooks.Patch(load, prefix: new HarmonyMethod(typeof(SharedForge), nameof(LeaveMap)));
            hooks.Patch(switchDoor, prefix: new HarmonyMethod(typeof(SharedForge), nameof(ObserveDoorWrite)));
            log.LogInfo("FORGE READY map=1100 building=116 door=117 input=G");
        }
        catch (Exception error) { Disable(error); }
    }

    private static void ObserveDoorWrite(InteractiveObject __0)
    {
        try { target?.ExternalWrite(__0); }
        catch (Exception error) { Disable(error); }
    }

    private static void Tick(RoamingManager __instance)
    {
        if (target == null) return;
        try
        {
            if (!channel.Negotiated)
            {
                target.Release();
                return;
            }
            bool? current = target.Observe(__instance);
            channel.Pump(current, target.Apply);
            if (current.HasValue && Input.GetKeyDown(KeyCode.G))
            {
                bool desired = !current.Value;
                var queued = channel.TryRequest(desired);
                log.LogInfo($"FORGE INPUT desiredOpen={desired} queued={queued} revision={channel.Revision}");
            }
            string state = channel.LastEvent;
            if (state != lastEvent)
            {
                lastEvent = state;
                log.LogInfo($"FORGE CHANNEL {state}");
            }
        }
        catch (Exception error) { Disable(error); }
    }

    // A normally open gateway still takes its original travel branch. Only
    // the free-open action on the exact door closed by this session is routed.
    private static bool BeforeStockAction(StartInteractiveWithObject __instance, StateMachineDataContainer __0)
    {
        if (target == null || !target.OwnsClosure || !channel.Negotiated ||
            __instance.interactiveType != StartInteractiveWithObject.InteractiveType.OpenDoor) return true;
        try
        {
            var data = __0.GetData<InteractiveObjectStateMachineData>(StateMachineDataTypes.Interactive_OnObjectSet);
            if (data == null || !target.Owns(data.interactiveObject)) return true;
            log.LogInfo($"FORGE STOCK_OPEN queued={channel.TryRequest(true)}");
            return false;
        }
        catch (Exception error) { Disable(error); return true; }
    }

    private static void LeaveMap()
    {
        try { target?.Release(); }
        catch (Exception error) { Disable(error); }
    }

    private static void Disable(Exception error)
    {
        log.LogError($"FORGE DISABLED {error}");
        Stop();
    }

    internal static void Stop()
    {
        try { target?.Release(); }
        catch (Exception error) { log.LogWarning($"Forge release failed: {error.Message}"); }
        target = null;
        channel = null;
        hooks?.UnpatchSelf();
        hooks = null;
    }
}
