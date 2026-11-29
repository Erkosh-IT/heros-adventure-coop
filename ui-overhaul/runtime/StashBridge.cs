using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using HerosAdventureCoop.Ui;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.UiIntegration;

internal static class StashBridge
{
    private const int DefaultItemId = 23204;
    private const BindingFlags Member = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
    private static Harmony patches;
    private static Type panel;
    private static MethodInfo update, legacyUpdate, liveTransferMethod;
    private static FieldInfo authority, legacyCanvas;
    private static Func<IUiSkin> resolveSkin;
    private static Func<bool> battleOwnsInput, hotkey;
    private static bool indicator, detached, blocked = true, viewFault, checkLegacyCanvas;
    private static bool visibilityKnown, lastVisibility;
    private static object controller;
    private static Action liveTick, liveRefresh;
    private static Func<bool> liveReady, livePending, liveBagReady;
    private static Func<long> liveRevision;
    private static Func<string> liveStatus, liveStatusDetail, liveRowsJson;
    private static Func<Guid> liveCampaign;
    private static NativeUiSkin nativeSkin;
    private static Guid session, campaign;
    private static string role, notice, lastPaintedKey;
    private static StashPresenter presenter;
    private static StashWindow window;
    private static long nextRefresh;
    private static readonly IntentSink sink = new();

    internal static void Install(Harmony harmony, Assembly core, Func<IUiSkin> skin, Func<bool> battle,
        Func<bool> shortcut, bool showIndicator)
    {
        patches = harmony;
        resolveSkin = skin;
        battleOwnsInput = battle;
        hotkey = shortcut;
        indicator = showIndicator;
        panel = core.GetType("HerosAdventureCoop.StashPanel", true);
        authority = panel.GetField("stash", Member);
        legacyCanvas = panel.GetField("canvas", Member);
        legacyUpdate = panel.GetMethod("Update", Member);
        update = AccessTools.DeclaredMethod(typeof(GameManager), "Update", Type.EmptyTypes);
        liveTick = panel.GetMethod("LiveTick", Member).CreateDelegate<Action>();
        liveRefresh = panel.GetMethod("LiveRefresh", Member).CreateDelegate<Action>();
        liveReady = panel.GetMethod("LiveReady", Member).CreateDelegate<Func<bool>>();
        livePending = panel.GetMethod("LivePending", Member).CreateDelegate<Func<bool>>();
        liveBagReady = panel.GetMethod("LiveBagReady", Member).CreateDelegate<Func<bool>>();
        liveRevision = panel.GetMethod("LiveRevision", Member).CreateDelegate<Func<long>>();
        liveStatus = panel.GetMethod("LiveStatus", Member).CreateDelegate<Func<string>>();
        liveStatusDetail = panel.GetMethod("LiveStatusDetail", Member).CreateDelegate<Func<string>>();
        liveRowsJson = panel.GetMethod("LiveRowsJson", Member).CreateDelegate<Func<string>>();
        liveCampaign = panel.GetMethod("LiveCampaign", Member).CreateDelegate<Func<Guid>>();
        liveTransferMethod = panel.GetMethod("LiveTransfer", Member);
        foreach (var name in new[] { "Open", "Close", "SelectPill", "SetQuantity", "Deposit", "Withdraw", "ReadView" })
            patches.Patch(panel.GetMethod(name, Member),
                prefix: new HarmonyMethod(typeof(StashBridge).GetMethod("On" + name, Member)));
    }

    private static void Attach(object active)
    {
        window?.Dispose(); window = null;
        controller = active;
        session = Guid.NewGuid();
        campaign = liveCampaign();
        role = (string)panel.GetField("role", Member).GetValue(null);
        presenter = new StashPresenter(sink);
        lastPaintedKey = null; nextRefresh = 0; blocked = true; notice = null; viewFault = false;
        visibilityKnown = false; lastVisibility = false;
        var oldCanvas = (GameObject)legacyCanvas.GetValue(null);
        if (oldCanvas) oldCanvas.SetActive(false);
        patches.Unpatch(update, legacyUpdate);
        detached = true;
        checkLegacyCanvas = true;
        RuntimeUi.Log.LogInfo("UI stash attached to " + role + " live zero-relog stash controller");
    }

    private static string BlockReason()
    {
        if (battleOwnsInput()) return "combat-ui-active";
        if (!RoamingManager.HasInstance) return "roaming-manager-unavailable";
        if (!RoamingManager.IsRoamingMode) return "not-roaming";
        if (GameManager.IsLoadingMap) return "loading-map";
        if (!MapManager.HasInstance) return "map-unavailable";
        int curMap = MapManager.Instance.GetCurMapID();
        if (curMap <= 0) return "no-active-map";
        if (MapManager.Instance.IsWorldMapID(curMap)) return "world-map";
        if (!RoamingManager.PlayerIsControlable) return "player-not-controllable";
        if (RoamingManager.PrepareToBattle) return "battle-preparing";
        if (RuntimeUi.NativeModal()) return "native-modal";
        return null;
    }
    private static bool IsBlocked() => BlockReason() != null;

    internal static void Tick()
    {
        if (authority == null) return;
        object active = authority.GetValue(null);
        if (active == null)
        {
            if (controller != null) { window?.Dispose(); window = null; presenter = null; controller = null; detached = false; }
            return;
        }
        if (!ReferenceEquals(active, controller)) { Attach(active); return; }
        if (checkLegacyCanvas)
        {
            var oldCanvas = (GameObject)legacyCanvas.GetValue(null);
            if (oldCanvas) oldCanvas.SetActive(false);
            checkLegacyCanvas = false;
        }
        try { liveTick(); }
        catch (Exception e)
        {
            RuntimeUi.Log.LogError("UI stash live tick failed: " + e);
            panel.GetMethod("Stop", Member).Invoke(null, null);
            return;
        }
        if (viewFault) return;
        try
        {
            bool previous = blocked;
            string blockReason = BlockReason();
            blocked = blockReason != null;
            bool visibleNow = window?.Visible ?? false;
            if (!visibilityKnown || previous != blocked || visibleNow != lastVisibility)
                RuntimeUi.Log.LogInfo($"UI stash visibility={(visibleNow ? "shown" : "hidden")} reason={(blocked ? blockReason : visibleNow ? "opened" : "closed-by-default")}");
            visibilityKnown = true; lastVisibility = visibleNow;
            if (window == null && !blocked)
            {
                var skin = resolveSkin();
                if (skin == null) return;
                nativeSkin = skin as NativeUiSkin;
                window = new StashWindow();
                window.Configure(presenter, sink, skin, indicator);
                nextRefresh = 0;
            }
            if (window == null) return;
            if (previous != blocked) { window.SetModalBlocked(blocked); nextRefresh = 0; }
            if (Environment.TickCount64 >= nextRefresh)
            {
                window.ApplySafeArea();
                Refresh();
                nextRefresh = Environment.TickCount64 + 200;
            }
            if (!blocked && !previous && Application.isFocused && hotkey())
            {
                if (presenter.Opened)
                {
                    window.Close();
                    RuntimeUi.Log.LogInfo("UI stash visibility=hidden reason=closed-by-hotkey");
                }
                else
                {
                    liveRefresh();
                    lastPaintedKey = null;
                    Refresh();
                    bool opened = window.Open();
                    if (opened)
                        RuntimeUi.Log.LogInfo("UI stash visibility=shown reason=hotkey");
                    else
                        RuntimeUi.Log.LogWarning($"UI stash open-blocked ready={liveReady()} bagReady={liveBagReady()} modal={blocked} status={liveStatus()}");
                }
            }
        }
        catch (Exception e)
        {
            viewFault = true; window?.Dispose(); window = null;
            RuntimeUi.Log.LogError("UI stash view disabled: " + e);
        }
    }

    private static List<StashRow> ParseRows(string json, bool canAct)
    {
        var rows = new List<StashRow>();
        if (string.IsNullOrEmpty(json)) return rows;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return rows;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                int id = el.GetProperty("id").GetInt32();
                int personal = el.GetProperty("p").GetInt32();
                int shared = el.GetProperty("s").GetInt32();
                string rawName = el.GetProperty("n").GetString();
                string name = nativeSkin?.ItemName(id);
                if (string.IsNullOrWhiteSpace(name)) name = string.IsNullOrWhiteSpace(rawName) ? "Item #" + id : rawName;
                rows.Add(new StashRow(id, name, "item:" + id, personal, shared, 0, canAct, ""));
            }
        }
        catch { }
        return rows;
    }

    private static void Refresh()
    {
        long rev = liveRevision();
        bool isReady = liveReady();
        bool isPending = livePending();
        bool bagOk = liveBagReady();
        string st = liveStatus();
        string detail = liveStatusDetail();
        string rowsJson = liveRowsJson();
        string key = $"{rev}|{isReady}|{isPending}|{bagOk}|{st}|{detail}|{blocked}|{notice}|{rowsJson}";
        if (key == lastPaintedKey) return;
        lastPaintedKey = key;

        if (!isPending)
            presenter.ResetSubmission();

        var kind = st == "Held" ? TransferStatus.Held : isPending ? TransferStatus.Pending : TransferStatus.Idle;
        bool current = isReady && rev >= presenter.Snapshot.Revision;
        bool eligible = !blocked && current && bagOk;
        var rows = ParseRows(rowsJson, eligible);

        presenter.SetEligibility(eligible);
        presenter.SetSnapshot(new StashSnapshot(
            session,
            campaign,
            Math.Max(rev, presenter.Snapshot.Revision),
            current,
            blocked,
            rows,
            kind,
            notice ?? detail ?? st,
            99,
            99));
        window?.Repaint();
    }

    private sealed class IntentSink : ITransferIntentSink
    {
        public bool Submit(TransferIntent intent)
        {
            if (controller == null || window == null || !presenter.Opened || blocked ||
                IsBlocked() || !liveReady() || livePending() ||
                intent.ItemId <= 0 || intent.Quantity < 1 || intent.Quantity > 99)
                return false;
            var args = new object[] { intent.ItemId, intent.Direction == TransferDirection.Deposit, intent.Quantity, null };
            bool accepted = (bool)liveTransferMethod.Invoke(null, args);
            string msg = args[3] as string;
            notice = accepted ? msg : (msg ?? "Transfer unavailable");
            lastPaintedKey = null;
            nextRefresh = 0;
            return accepted;
        }
    }

    private static bool OnOpen()
    {
        if (!detached) return true;
        if (window != null && !blocked)
        {
            liveRefresh();
            lastPaintedKey = null;
            Refresh();
            window.Open();
        }
        return false;
    }
    private static bool OnClose() { if (!detached) return true; window?.Close(); return false; }
    private static bool OnSelectPill() { if (!detached) return true; presenter.Select(DefaultItemId); window?.Repaint(); return false; }
    private static bool OnSetQuantity(int __0) { if (!detached) return true; window?.SetQuantity(__0); return false; }
    private static bool OnDeposit() { if (!detached) return true; window?.Confirm(TransferDirection.Deposit); return false; }
    private static bool OnWithdraw() { if (!detached) return true; window?.Confirm(TransferDirection.Withdraw); return false; }
    private static bool OnReadView(ref string __result)
    {
        if (!detached || controller == null) return true;
        __result = JsonSerializer.Serialize(new
        {
            Role = role,
            Open = presenter.Opened,
            Selected = presenter.SelectedItemId > 0,
            SelectedItemId = presenter.SelectedItemId,
            Quantity = presenter.Quantity,
            Ready = liveReady(),
            DialogueOwnsInput = blocked,
            Visible = window?.Visible ?? false,
            RowCount = presenter.Rows.Count,
            Revision = liveRevision(),
            Pending = livePending(),
            Status = liveStatus(),
            Transfer = liveStatusDetail()
        });
        return false;
    }

    internal static void Stop()
    {
        window?.Dispose(); window = null;
        if (detached && authority.GetValue(null) != null && panel.GetField("hooks", Member).GetValue(null) is Harmony original)
            original.Patch(update, postfix: new HarmonyMethod(legacyUpdate));
        detached = false; authority = null; controller = null; presenter = null; lastPaintedKey = null;
    }
}
