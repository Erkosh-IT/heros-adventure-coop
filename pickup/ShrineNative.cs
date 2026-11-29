using System;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Net;
using UnityEngine;
using WuLin;
using WuLin.StateMachine;

namespace HerosAdventureCoop;

internal readonly record struct ShrineSample(bool Ready, bool Picked, int Count, GridPosition Position);
internal enum ShrineApply { Deferred, Verified, Ambiguous }

internal sealed class ShrineNative : IDisposable
{
    private const int MapId = 1301, BuildingId = 11, ItemId = 23204, Quantity = 2;
    private static readonly Vector3Int Cell = new(2, 2, 0);
    private static ShrineNative active;
    private readonly ManualLogSource log;
    private readonly Action<ShrineSample> onClick;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private Harmony hooks;
    private RoamingManager roaming;
    private HeldClick held;
    private ActionNode permitNode;
    private IntPtr permitContext;
    private string lastFailure;

    private sealed record Live(MapManager Map, Player Player, InteractiveObject Object,
        SaveObjectMapManager.BuildingData Record, ShrineSample Sample);
    private sealed record HeldClick(ActionNode Node, bool Alternate, Live Origin, int Scene, int PlayerScene, float At);

    internal ShrineNative(ManualLogSource log, Action<ShrineSample> onClick)
    {
        this.log = log;
        this.onClick = onClick ?? throw new ArgumentNullException(nameof(onClick));
    }

    internal void Install()
    {
        if (hooks != null || active != null) throw new InvalidOperationException("Shrine hook already installed");
        var arguments = new[] { typeof(StateMachineDataContainer) };
        var ordinary = AccessTools.DeclaredMethod(typeof(StartInteractiveWithObject), "InvokeAction", arguments);
        var alternate = AccessTools.DeclaredMethod(typeof(StartInteractiveWithObjectActionNode), "InvokeAction", arguments);
        if (ordinary == null || alternate == null) throw new MissingMethodException("Expected both native OpenChest actions");
        hooks = new Harmony("local.herosadventure.coop.shrine");
        try
        {
            hooks.Patch(ordinary, prefix: new HarmonyMethod(typeof(ShrineNative), nameof(Ordinary)));
            hooks.Patch(alternate, prefix: new HarmonyMethod(typeof(ShrineNative), nameof(Alternate)));
            active = this;
            log.LogInfo("SHRINE HOOK ready map=1301 building=11 item=23204");
        }
        catch { Dispose(); throw; }
    }

    private static bool Ordinary(StartInteractiveWithObject __instance, StateMachineDataContainer __0) =>
        active == null || __instance.interactiveType != StartInteractiveWithObject.InteractiveType.OpenChest ||
        active.BeforeOpen(__instance, false, __0);

    private static bool Alternate(StartInteractiveWithObjectActionNode __instance, StateMachineDataContainer __0) =>
        active == null || __instance.interactiveType != StartInteractiveWithObjectActionNode.InteractiveType.OpenChest ||
        active.BeforeOpen(__instance, true, __0);

    private bool BeforeOpen(ActionNode node, bool alternate, StateMachineDataContainer context)
    {
        if (Environment.CurrentManagedThreadId != thread) return false;
        bool onMap = false;
        try
        {
            onMap = MapManager.HasInstance && MapManager.Instance.GetCurMapID() == MapId;
            if (!onMap) return true;
            var data = context?.GetData<InteractiveObjectStateMachineData>(StateMachineDataTypes.Interactive_OnObjectSet);
            var target = data?.interactiveObject;
            if (!target) return false;
            if (target.SaveID != BuildingId) return true;
            // Only the exact synthetic context, during the one authorized call, may pass.
            if (permitContext != IntPtr.Zero && context.Pointer == permitContext && permitNode == node)
            {
                permitContext = IntPtr.Zero;
                return true;
            }
            var state = Read();
            if (state == null || state.Object != target || state.Sample.Picked ||
                !data.isChest || !data.couldOpenNoCost || !Adjacent(state.Sample.Position))
                return false;
            held = new(node, alternate, state, target.gameObject.scene.handle, state.Player.gameObject.scene.handle, Time.realtimeSinceStartup);
            log.LogInfo($"SHRINE CLICK map={MapId} building={BuildingId} count={state.Sample.Count} grid={state.Sample.Position} alternate={alternate}");
            onClick(state.Sample);
        }
        catch (Exception ex) { Fail("click", ex); }
        return !onMap;
    }

    // Native evidence for this one-tile object places the player on its cardinal neighbor.
    private static bool Adjacent(GridPosition p) => p.Map == MapId && p.Z == Cell.z &&
        Math.Abs(p.X - Cell.x) + Math.Abs(p.Y - Cell.y) == 1;

    private Live Read()
    {
        if (Environment.CurrentManagedThreadId != thread) return null;
        if (!roaming && RoamingManager.HasInstance) roaming = RoamingManager.Instance;
        if (!roaming || GameManager.IsLoadingMap || !RoamingManager.IsRoamingMode || RoamingManager.IsInStory ||
            RoamingManager.PrepareToBattle || !MapManager.HasInstance || !PlayerTeamManager.HasInstance) return null;
        var player = roaming.player;
        var map = MapManager.Instance;
        if (!player || !player.gameObject.activeInHierarchy || !map || map.GetCurMapID() != MapId) return null;
        var entities = map.mMapEntityList;
        if (entities == null || !entities.TryGetValue(MapId, out var entity) || entity == null ||
            entity.mMapID != MapId || !entity.objMap) return null;
        var tr = entity.GetBuildingTransformBySaveID(BuildingId);
        if (!tr || tr.name != "xianglu1_2_2" || !tr.parent || tr.parent.name != "Building" ||
            !tr.IsChildOf(entity.objMap.transform) || !tr.gameObject.activeInHierarchy ||
            tr.gameObject.scene.handle != entity.objMap.scene.handle) return null;
        var obj = tr.GetComponent<InteractiveObject>();
        if (!obj || obj.SaveID != BuildingId || obj.m_pos != Cell || (int)obj.clickType != 1 ||
            (int)obj.buildingType != 1 || obj.isOwnerPerson || obj.BelongNpcID != 0 || obj.FactionID != -1 ||
            !string.IsNullOrEmpty(obj.StoryTag) || (obj.OpenCondition?.Count ?? 0) != 0 ||
            obj.HiddenItems == null || obj.HiddenItems.Count != 1) return null;
        var item = obj.HiddenItems[0];
        if (item == null || (int)item.Type != 0 || item.TempID != ItemId || item.Num != Quantity) return null;
        var container = map.dataContainer;
        var maps = container != null && container.isInited ? container.initedObject?.MapDataList : null;
        if (maps == null || !maps.TryGetValue(MapId, out var level) || level?.BuildingList == null ||
            !level.BuildingList.TryGetValue(BuildingId, out var record) || record == null) return null;
        var pack = PlayerTeamManager.Instance.TeamInventory;
        if (pack == null) return null;
        int count = pack.GetItemCountById(ItemId);
        if (count < 0 || map.IsPicked(obj) != record.HiddenItemsPicked) return null;
        var p = player.Pos;
        return new(map, player, obj, record, new(true, record.HiddenItemsPicked, count, new(MapId, p.x, p.y, p.z)));
    }

    internal ShrineSample Observe(RoamingManager current)
    {
        if (Environment.CurrentManagedThreadId != thread) return default;
        roaming = current;
        try
        {
            var state = Read();
            if (held != null && (state == null || !Same(held.Origin, state) || state.Sample.Picked ||
                Time.realtimeSinceStartup - held.At > 20f)) ForgetClick();
            return state?.Sample ?? default;
        }
        catch (Exception ex) { Fail("observe", ex); return default; }
    }

    private static bool Same(Live origin, Live now) => origin.Object == now.Object && origin.Player == now.Player &&
        origin.Map == now.Map && origin.Record.Pointer == now.Record.Pointer;

    private bool Eligible(Live now)
    {
        if (held == null || !held.Node || now == null || !Same(held.Origin, now) ||
            held.Scene != now.Object.gameObject.scene.handle || held.PlayerScene != now.Player.gameObject.scene.handle || now.Sample.Picked ||
            now.Sample.Count != held.Origin.Sample.Count || !Adjacent(now.Sample.Position) ||
            Time.realtimeSinceStartup - held.At > 20f) return false;
        var owner = now.Map.GetOwner(now.Object.transform);
        return owner == null || !GameUtil.IsOwnerValidAndWillStopPlayer(owner);
    }

    internal bool CanGrant
    {
        get { try { return Eligible(Read()); } catch (Exception ex) { Fail("preflight", ex); return false; } }
    }

    internal ShrineApply Grant(int expectedBefore)
    {
        bool begun = false;
        try
        {
            var before = Read();
            if (!Eligible(before) || before.Sample.Count != expectedBefore || expectedBefore > int.MaxValue - Quantity)
                return ShrineApply.Deferred;
            var click = held;
            var data = new InteractiveObjectStateMachineData();
            data.Init(before.Object);
            if (data.interactiveObject != before.Object || !data.isChest || !data.couldOpenNoCost) return ShrineApply.Deferred;
            var context = new StateMachineDataContainer((StateMachineInstance)null);
            context.SetData(StateMachineDataTypes.Interactive_OnObjectSet, data);
            // Resolve the declared node type on the native object to preserve its actual virtual action.
            var ordinary = click.Alternate ? null : click.Node.TryCast<StartInteractiveWithObject>();
            var alternate = click.Alternate ? click.Node.TryCast<StartInteractiveWithObjectActionNode>() : null;
            if ((!ordinary || ordinary.interactiveType != StartInteractiveWithObject.InteractiveType.OpenChest) &&
                (!alternate || alternate.interactiveType != StartInteractiveWithObjectActionNode.InteractiveType.OpenChest))
                return ShrineApply.Deferred;
            permitNode = click.Node;
            permitContext = context.Pointer;
            held = null;
            begun = true;
            if (ordinary) ordinary.InvokeAction(context); else alternate.InvokeAction(context);
            var after = Read();
            bool ok = after != null && Same(before, after) && after.Sample.Picked && after.Sample.Count == expectedBefore + Quantity;
            log.LogInfo($"SHRINE GRANT verified={ok} before={expectedBefore} after={after?.Sample.Count} picked={after?.Sample.Picked}");
            return ok ? ShrineApply.Verified : ShrineApply.Ambiguous;
        }
        catch (Exception ex) { Fail("grant", ex); return begun ? ShrineApply.Ambiguous : ShrineApply.Deferred; }
        finally { permitNode = null; permitContext = IntPtr.Zero; }
    }

    internal ShrineApply Mark(int expectedBefore)
    {
        bool begun = false;
        try
        {
            var before = Read();
            if (before == null || before.Sample.Count != expectedBefore) return ShrineApply.Deferred;
            if (before.Sample.Picked) return ShrineApply.Verified;
            begun = true;
            before.Map.PickHiddenItem(before.Object);
            var after = Read();
            bool ok = after != null && Same(before, after) && after.Sample.Picked && after.Sample.Count == expectedBefore;
            log.LogInfo($"SHRINE REPLICA verified={ok} before={expectedBefore} after={after?.Sample.Count} picked={after?.Sample.Picked}");
            return ok ? ShrineApply.Verified : ShrineApply.Ambiguous;
        }
        catch (Exception ex) { Fail("mark", ex); return begun ? ShrineApply.Ambiguous : ShrineApply.Deferred; }
    }

    internal void ForgetClick() => held = null;

    private void Fail(string operation, Exception ex)
    {
        string message = $"{operation} {ex.GetType().Name}: {ex.Message}";
        if (message != lastFailure) log.LogWarning("SHRINE NATIVE " + message);
        lastFailure = message;
    }

    public void Dispose()
    {
        if (ReferenceEquals(active, this)) active = null;
        hooks?.UnpatchSelf();
        hooks = null;
        held = null;
        permitNode = null;
        permitContext = IntPtr.Zero;
        roaming = null;
    }
}
