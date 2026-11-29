using System;
using System.Collections.Generic;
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
    private static readonly Dictionary<(int Map, int Building), ShrineNative> instances = new();
    private static Harmony hooks;
    private readonly CollectibleDefinition definition;
    private readonly Vector3Int cell;
    private bool installed;
    private readonly ManualLogSource log;
    private readonly Action<ShrineSample> onClick;
    private readonly int thread = Environment.CurrentManagedThreadId;

    private RoamingManager roaming;
    private HeldClick held;
    private ActionNode permitNode;
    private IntPtr permitContext;
    private string lastFailure;

    private sealed record Live(MapManager Map, Player Player, InteractiveObject Object,
        SaveObjectMapManager.BuildingData Record, ShrineSample Sample);
    private sealed record HeldClick(ActionNode Node, bool Alternate, Live Origin, int Scene, int PlayerScene, float At);

    internal ShrineNative(ManualLogSource log, CollectibleDefinition definition, Action<ShrineSample> onClick)
    {
        this.log = log;
        this.definition = definition ?? throw new ArgumentNullException(nameof(definition));
        cell = new Vector3Int(definition.X, definition.Y, definition.Z);
        this.onClick = onClick ?? throw new ArgumentNullException(nameof(onClick));
    }

    internal void Install()
    {
        if (installed || instances.ContainsKey((definition.Map,definition.Building)))
            throw new InvalidOperationException("Collectible already registered");
        if (hooks == null)
        {
            var arguments = new[] { typeof(StateMachineDataContainer) };
            var ordinary = AccessTools.DeclaredMethod(typeof(StartInteractiveWithObject), "InvokeAction", arguments);
            var alternate = AccessTools.DeclaredMethod(typeof(StartInteractiveWithObjectActionNode), "InvokeAction", arguments);
            if (ordinary == null || alternate == null) throw new MissingMethodException("Expected both native OpenChest actions");
            var shared = new Harmony("local.herosadventure.coop.collectibles");
            try
            {
                shared.Patch(ordinary, prefix: new HarmonyMethod(typeof(ShrineNative), nameof(Ordinary)));
                shared.Patch(alternate, prefix: new HarmonyMethod(typeof(ShrineNative), nameof(Alternate)));
                hooks = shared;
            }
            catch { shared.UnpatchSelf(); throw; }
        }
        instances.Add((definition.Map,definition.Building),this);
        installed = true;
        log.LogInfo($"SHRINE HOOK ready map={definition.Map} building={definition.Building} item={definition.Item}");
    }

    private static bool Ordinary(StartInteractiveWithObject __instance, StateMachineDataContainer __0) =>
        __instance.interactiveType != StartInteractiveWithObject.InteractiveType.OpenChest ||
        Dispatch(__instance, false, __0);

    private static bool Alternate(StartInteractiveWithObjectActionNode __instance, StateMachineDataContainer __0) =>
        __instance.interactiveType != StartInteractiveWithObjectActionNode.InteractiveType.OpenChest ||
        Dispatch(__instance, true, __0);

    private static bool Dispatch(ActionNode node, bool alternate, StateMachineDataContainer context)
    {
        ShrineNative candidate = null;
        try
        {
            if (!MapManager.HasInstance) return true;
            int map = MapManager.Instance.GetCurMapID();
            foreach (var item in instances.Values)
            {
                if (item.definition.Map == map) { candidate = item; break; }
            }
            if (candidate == null) return true;
            if (Environment.CurrentManagedThreadId != candidate.thread) return false;
            var data = context?.GetData<InteractiveObjectStateMachineData>(StateMachineDataTypes.Interactive_OnObjectSet);
            var target = data?.interactiveObject;
            if (!target) return false;
            if (!instances.TryGetValue((map,target.SaveID),out var entry)) return true;
            return entry.BeforeOpen(node, alternate, context, data, target);
        }
        catch (Exception e) { candidate?.Fail("dispatch",e); return false; }
    }

    private bool BeforeOpen(ActionNode node, bool alternate, StateMachineDataContainer context,
        InteractiveObjectStateMachineData data, InteractiveObject target)
    {
        try
        {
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
            log.LogInfo($"SHRINE CLICK map={definition.Map} building={definition.Building} count={state.Sample.Count} grid={state.Sample.Position} alternate={alternate}");
            onClick(state.Sample);
        }
        catch (Exception ex) { Fail("click", ex); }
        return false;
    }

    // Native evidence for this one-tile object places the player on its cardinal neighbor.
    private bool Adjacent(GridPosition p) => p.Map == definition.Map && p.Z == cell.z &&
        Math.Abs(p.X - cell.x) + Math.Abs(p.Y - cell.y) == 1;

    private Live Read()
    {
        if (Environment.CurrentManagedThreadId != thread) return null;
        if (!roaming && RoamingManager.HasInstance) roaming = RoamingManager.Instance;
        if (!roaming || GameManager.IsLoadingMap || !RoamingManager.IsRoamingMode || RoamingManager.IsInStory ||
            RoamingManager.PrepareToBattle || !MapManager.HasInstance || !PlayerTeamManager.HasInstance) return null;
        var player = roaming.player;
        var map = MapManager.Instance;
        if (!player || !player.gameObject.activeInHierarchy || !map || map.GetCurMapID() != definition.Map) return null;
        var entities = map.mMapEntityList;
        if (entities == null || !entities.TryGetValue(definition.Map, out var entity) || entity == null ||
            entity.mMapID != definition.Map || !entity.objMap) return null;
        var tr = entity.GetBuildingTransformBySaveID(definition.Building);
        if (!tr || tr.name != definition.Name || !tr.parent || tr.parent.name != "Building" ||
            !tr.IsChildOf(entity.objMap.transform) || !tr.gameObject.activeInHierarchy ||
            tr.gameObject.scene.handle != entity.objMap.scene.handle) return null;
        var obj = tr.GetComponent<InteractiveObject>();
        if (!obj || obj.SaveID != definition.Building || obj.m_pos != cell || (int)obj.clickType != 1 ||
            (int)obj.buildingType != 1 || obj.isOwnerPerson || obj.BelongNpcID != 0 || obj.FactionID != -1 ||
            obj.blockwidth != 1 || obj.blockheight != 1 || !string.IsNullOrEmpty(obj.StoryTag) || (obj.OpenCondition?.Count ?? 0) != 0 ||
            obj.HiddenItems == null || obj.HiddenItems.Count != 1) return null;
        var item = obj.HiddenItems[0];
        if (item == null || (int)item.Type != 0 || item.TempID != definition.Item || item.Num != definition.Quantity) return null;
        var container = map.dataContainer;
        var maps = container != null && container.isInited ? container.initedObject?.MapDataList : null;
        if (maps == null || !maps.TryGetValue(definition.Map, out var level) || level?.BuildingList == null ||
            !level.BuildingList.TryGetValue(definition.Building, out var record) || record == null) return null;
        var pack = PlayerTeamManager.Instance.TeamInventory;
        if (pack == null) return null;
        int count = pack.GetItemCountById(definition.Item);
        if (count < 0 || map.IsPicked(obj) != record.HiddenItemsPicked) return null;
        var p = player.Pos;
        return new(map, player, obj, record, new(true, record.HiddenItemsPicked, count, new(definition.Map, p.x, p.y, p.z)));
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
            if (!Eligible(before) || before.Sample.Count != expectedBefore || expectedBefore > int.MaxValue - definition.Quantity)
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
            bool ok = after != null && Same(before, after) && after.Sample.Picked && after.Sample.Count == expectedBefore + definition.Quantity;
            log.LogInfo($"SHRINE GRANT verified={ok} map={definition.Map} building={definition.Building} item={definition.Item} before={expectedBefore} after={after?.Sample.Count} picked={after?.Sample.Picked}");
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
            log.LogInfo($"SHRINE REPLICA verified={ok} map={definition.Map} building={definition.Building} item={definition.Item} before={expectedBefore} after={after?.Sample.Count} picked={after?.Sample.Picked}");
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
        if (installed) instances.Remove((definition.Map,definition.Building));
        installed = false;
        if (instances.Count == 0)
        {
            hooks?.UnpatchSelf();
            hooks = null;
        }
        held = null;
        permitNode = null;
        permitContext = IntPtr.Zero;
        roaming = null;
    }
}
