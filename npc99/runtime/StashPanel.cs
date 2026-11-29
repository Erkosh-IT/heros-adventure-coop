using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Net;
using HerosAdventureCoop.Stash;
using UnityEngine;
using UnityEngine.UI;
using WuLin;

namespace HerosAdventureCoop;

internal static class StashPanel
{
    private const int MaxQuantity = 99;
    private static Harmony hooks;
    private static ManualLogSource log;
    // Retained field names (`stash`, `native`, `canvas`, `role`) so StashBridge reflection binds cleanly.
    private static LiveStashRuntime stash;
    private static NativeLiveStashBag native;
    private static GameObject canvas;
    private static bool opened, dialogueOwnsInput;
    private static int selectedItemId = 23204;
    private static int quantity = 1;
    private static string role, actionMessage;

    internal static void Start(ManualLogSource logger, bool host, string ip, int port, string token, string campaign, bool bootstrap, CoopNetworkSettings net = null)
    {
        log = logger;
        role = host ? "Host" : "Join";
        try
        {
            bool lan = net?.AllowNonLoopback == true;
            if ((!lan && ip != "127.0.0.1") || port < 1 || port > 65532 || !Guid.TryParseExact(campaign, "D", out var id) || id == Guid.Empty)
                throw new InvalidDataException("Expected a valid campaign GUID and movement port");

            if (!lan)
            {
                if (Environment.UserName != "Hero" + role || !string.Equals(Paths.GameRootPath, @"C:\HeroDual\" + role, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Wrong test role or installation");
                bool desktopScope = string.Equals(Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE"), "1", StringComparison.Ordinal) &&
                    Environment.UserName == "Hero" + role && string.Equals(Paths.GameRootPath, @"C:\HeroDual\" + role, StringComparison.OrdinalIgnoreCase);
                bool networked = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0);
                if (networked && !desktopScope && !DesktopPolicy.Verify(role)) throw new InvalidOperationException("Desktop network policy unavailable");
                if (desktopScope) log.LogInfo($"STASH LIVE verified desktop scope accepted role={role}; stash transport remains loopback-only");
            }
            else
            {
                log.LogInfo($"STASH LIVE LAN/VPN transport enabled role={role} bind={net.BindAddress} host={net.HostAddress} port={port + 3} auth=HMAC");
            }

            native = new NativeLiveStashBag();
            string stashRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HerosAdventureCoop");
            log.LogInfo($"STASH LIVE storage root={stashRoot}");
            stash = new LiveStashRuntime(host, ip, checked(port + 3), id, token, stashRoot, native, net);
            stash.Trace = message => log.LogInfo(message);
            hooks = new Harmony("local.herosadventure.coop.playablestash");
            hooks.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "Update", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(StashPanel), nameof(Update)));
            log.LogInfo($"STASH LIVE READY role={role} mode={(lan ? "LanVpn" : "Loopback")} campaign={id:N}");
        }
        catch (Exception ex)
        {
            try { logger?.LogError("STASH LIVE startup failed: " + ex.ToString()); } catch { }
            Stop();
        }
    }

    // Bridge-facing multi-item live API (called via reflection by StashBridge in GameUi.dll)
    internal static void LiveTick() => stash?.Tick();
    internal static void LiveRefresh() => stash?.RequestRefresh();
    internal static bool LiveReady() => stash?.Ready ?? false;
    internal static bool LivePending() => stash?.Pending ?? false;
    internal static long LiveRevision() => stash?.Revision ?? 0;
    internal static string LiveStatus() => stash?.Status ?? "Unavailable";
    internal static string LiveStatusDetail() => stash?.StatusDetail ?? "Unavailable";
    internal static Guid LiveCampaign() => stash?.Campaign ?? Guid.Empty;
    internal static bool LiveBagReady() => native?.IsRoamingReady ?? false;
    internal static string LiveRowsJson()
    {
        if (stash == null) return "[]";
        var rows = stash.BuildRows();
        var dto = new object[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            dto[i] = new { id = r.ItemId, p = r.PersonalCount, s = r.SharedAvailable, n = r.Name };
        }
        return System.Text.Json.JsonSerializer.Serialize(dto);
    }
    internal static bool LiveTransfer(int itemId, bool deposit, int qty, out string message)
    {
        message = "Stash unavailable";
        if (stash == null) return false;
        bool ok = stash.RequestTransfer(itemId, deposit, qty, out message);
        actionMessage = message;
        log?.LogInfo($"STASH LIVE request role={role} item={itemId} deposit={deposit} qty={qty} ok={ok} msg={message}");
        return ok;
    }

    // Compatibility entry points patched by StashBridge
    internal static void Open() { if (stash == null || dialogueOwnsInput) return; opened = true; actionMessage = null; stash.RequestRefresh(); }
    internal static void Close() { opened = false; }
    internal static void SelectPill() { if (!opened) return; selectedItemId = 23204; actionMessage = null; }
    internal static void SetQuantity(int value) { if (!opened) return; quantity = Math.Clamp(value, 1, MaxQuantity); actionMessage = null; }
    internal static void Deposit() => LiveTransfer(selectedItemId, true, quantity, out _);
    internal static void Withdraw() => LiveTransfer(selectedItemId, false, quantity, out _);
    internal static string ReadView() => System.Text.Json.JsonSerializer.Serialize(new
    {
        Role = role,
        Open = opened,
        Selected = selectedItemId > 0,
        SelectedItemId = selectedItemId,
        Quantity = quantity,
        Ready = stash?.Ready ?? false,
        DialogueOwnsInput = dialogueOwnsInput,
        Visible = canvas && canvas.activeSelf,
        Available = stash?.SharedCountOf(selectedItemId) ?? 0,
        Reserved = 0,
        Revision = stash?.Revision ?? 0,
        Pending = stash?.Pending ?? false,
        Status = stash?.Status ?? "Unavailable",
        Transfer = stash?.StatusDetail ?? actionMessage,
        Local = native != null && native.IsRoamingReady && native.ReadEligiblePersonalItems().TryGetValue(selectedItemId, out int c) ? (int?)c : null
    });

    private static void Update()
    {
        try
        {
            stash?.Tick();
            dialogueOwnsInput = InteractiveUi.IsActive() || NpcBigTalk.IsShowing();
        }
        catch (Exception ex)
        {
            try { log?.LogError("STASH LIVE unavailable: " + ex.ToString()); } catch { }
            Stop();
        }
    }

    internal static void Stop()
    {
        var oldHooks = hooks; hooks = null;
        try { oldHooks?.UnpatchSelf(); } catch { }
        var oldStash = stash; stash = null;
        try { oldStash?.Dispose(); } catch { }
        var oldCanvas = canvas; canvas = null;
        try { if (oldCanvas) { oldCanvas.SetActive(false); UnityEngine.Object.Destroy(oldCanvas); } } catch { }
        native = null; opened = dialogueOwnsInput = false; quantity = 1; actionMessage = null;
    }
}
