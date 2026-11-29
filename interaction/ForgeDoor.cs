using System;
using BepInEx.Logging;
using HerosAdventureCoop.Net;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop;

internal sealed class ForgeDoor
{
    internal static readonly DoorTarget Target = new(1100, 116, 117, 23, 25, 0, 2);
    private static readonly Vector3Int Cell = new(23, 25, 0);
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly ManualLogSource log;
    private RoamingManager roaming;
    private InteractiveObject closure;
    private Player ownerPlayer;
    private DoorObject ownerDoor;
    private IntPtr ownerRecord;
    private bool writing;
    private string lastProblem;
    private string lastObservation;

    internal ForgeDoor(ManualLogSource log) => this.log = log;
    internal bool OwnsClosure => Owns(closure);

    internal bool Owns(InteractiveObject target) =>
        Environment.CurrentManagedThreadId == thread && target && closure && closure == target;

    // A native script can legitimately reclaim an object, even by writing its current value.
    internal void ExternalWrite(InteractiveObject target)
    {
        if (!writing && Owns(target)) Forget();
    }

    private void Forget()
    {
        closure = null;
        ownerDoor = null;
        ownerPlayer = null;
        ownerRecord = IntPtr.Zero;
    }

    private sealed record State(MapManager Map, Player Player, InteractiveObject Building,
        DoorObject Door, SaveObjectMapManager.DoorData Record, Transform ClosedView, Transform OpenView);

    private bool Read(out State state, out bool open, bool requireAgreement = true)
    {
        state = null;
        open = false;
        if (Environment.CurrentManagedThreadId != thread || !roaming || GameManager.IsLoadingMap ||
            !RoamingManager.IsRoamingMode || !MapManager.HasInstance) return false;
        var player = roaming.player;
        var map = MapManager.Instance;
        if (!map || map.GetCurMapID() != Target.Map) { lastObservation = null; return false; }
        if (!player || !player.gameObject.activeInHierarchy || !RoamingManager.PlayerIsControlable ||
            RoamingManager.IsInStory) return Unavailable("player unavailable, uncontrolled or in story");
        var entities = map.mMapEntityList;
        if (entities == null || !entities.TryGetValue(Target.Map, out var entity) || entity == null ||
            entity.mMapID != Target.Map || !entity.objMap) return Unavailable("active map entity missing");
        var tr = entity.GetBuildingTransformBySaveID(Target.Building);
        if (!tr || tr.name != "DOOR_4_23_25" || !tr.parent || tr.parent.name != "Building" ||
            !tr.IsChildOf(entity.objMap.transform) || !tr.gameObject.activeInHierarchy ||
            tr.gameObject.scene.handle != player.gameObject.scene.handle) return Unavailable("building 116 hierarchy or scene mismatch");
        var b = tr.GetComponent<InteractiveObject>();
        var d = tr.GetComponent<DoorObject>();
        if (!b || !d || b.SaveID != Target.Building || d.SaveID != Target.Door || b.m_pos != Cell ||
            !b.mCanBlock || (int)b.buildingType != 21 || (int)b.clickType != 0 || b.isOwnerPerson ||
            b.FactionID != -1 || b.BelongNpcID != 0 || !string.IsNullOrEmpty(b.StoryTag) ||
            (b.OpenCondition?.Count ?? 0) != 0 || (b.HiddenItems?.Count ?? 0) != 0 ||
            d.ForceLockState || d.passPos == null || d.passPos.Count != 1 || d.passPos[0] != Vector3Int.zero)
            return Unavailable("native identity, authored fields, passage or force lock mismatch");
        var container = map.dataContainer;
        var records = container != null && container.isInited ? container.initedObject?.MapDataList : null;
        if (records == null || !records.TryGetValue(Target.Map, out var mapData) || mapData?.DoorList == null ||
            !mapData.DoorList.TryGetValue(Target.Door, out var record) || record == null)
            return Unavailable("existing native map door save record missing");
        if (record.ForceLockState) return Unavailable("force lock in saved door record");
        var closedView = tr.Find("View");
        var openView = tr.Find("View_Open");
        open = d.Open;
        if (!closedView || !openView) return Unavailable("authored art children missing");
        if (requireAgreement)
        {
            bool blocked = map.IsBlock(Cell);
            if (openView.gameObject.activeSelf != open || closedView.gameObject.activeSelf == open ||
                record.Open != open || blocked == open)
                return Unavailable($"inconsistent open={open} blocked={blocked} savedOpen={record.Open} openView={openView.gameObject.activeSelf} closedView={closedView.gameObject.activeSelf}");
        }
        if (closure && (closure != b || ownerDoor != d || ownerPlayer != player ||
            ownerRecord != record.Pointer || open)) Forget();
        state = new(map, player, b, d, record, closedView, openView);
        return true;
    }

    private bool Unavailable(string reason)
    {
        if (lastObservation != reason) log.LogInfo("FORGE unavailable: " + reason);
        lastObservation = reason;
        return false;
    }

    internal bool? Observe(RoamingManager current)
    {
        if (Environment.CurrentManagedThreadId != thread) return null;
        roaming = current;
        try
        {
            if (!Read(out var s, out bool open)) return null;
            // Never advertise an unrelated saved or story-authored closure as shared state.
            if (!open && !Owns(s.Building)) { Unavailable("pre-existing closure"); return null; }
            if (lastObservation != "ready") log.LogInfo("FORGE ready: map=1100 building=116 door=117 open=" + open);
            lastObservation = "ready";
            return open;
        }
        catch (Exception ex) { Problem("observe", ex); return null; }
    }

    internal bool Apply(DoorOperation op)
    {
        if (Environment.CurrentManagedThreadId != thread) return false;
        try
        {
            if (!Read(out var s, out bool open) || op.Local.Map != Target.Map ||
                op.Remote.Map != Target.Map || s.Player.Pos != Grid(op.Local) ||
                op.Actor is < 0 or > 1) return false;
            if (!op.Replica && !Target.InReach(op.Actor == 0 ? op.Local : op.Remote)) return false;
            if (!open && !Owns(s.Building)) return false;
            if (op.Desired == open) return true;
            if (!op.Desired && (Grid(op.Local) == Cell || Grid(op.Remote) == Cell ||
                s.Map.GetNpcObjectByCell(Cell))) return false;
            return Write(s, op.Desired);
        }
        catch (Exception ex) { Problem("apply", ex); return false; }
    }

    private static Vector3Int Grid(GridPosition p) => new(p.X, p.Y, p.Z);

    private bool Write(State before, bool open)
    {
        bool accepted = false;
        writing = true;
        try
        {
            before.Map.DoorSwitch(before.Building, open, false);
            // Establish ownership only for a synchronous write on the exact original object.
            if (!open && !before.Door.Open)
            {
                closure = before.Building;
                ownerDoor = before.Door;
                ownerPlayer = before.Player;
                ownerRecord = before.Record.Pointer;
            }
            if (!Read(out var after, out bool actual) || actual != open || after.Building != before.Building ||
                after.Door != before.Door || after.Record.Pointer != before.Record.Pointer)
            {
                log.LogWarning("FORGE native write did not pass immediate state, art, save-record and walkability readback");
                return false;
            }
            if (open) Forget();
            accepted = true;
            log.LogInfo($"FORGE native map=1100 building=116 door=117 cell=(23,25,0) open={actual} " +
                $"blocked={after.Map.IsBlock(Cell)} savedOpen={after.Record.Open} openView={after.OpenView.gameObject.activeSelf} " +
                $"closedView={after.ClosedView.gameObject.activeSelf}");
            return true;
        }
        finally
        {
            writing = false;
            if (!open && !accepted) RestorePartial(before);
        }
    }

    private void RestorePartial(State before)
    {
        try
        {
            // Even a throwing unforced native call can have changed the open bit before updating its record.
            if (!Read(out var live, out bool open, false) || open || live.Building != before.Building ||
                live.Door != before.Door || live.Player != before.Player || live.Record.Pointer != before.Record.Pointer)
            {
                log.LogWarning("FORGE partial close recovery skipped; exact still-closed, unlocked instance was unavailable");
                return;
            }
            writing = true;
            live.Map.DoorSwitch(live.Building, true, false);
            bool restored = Read(out _, out bool restoredOpen) && restoredOpen;
            log.LogWarning("FORGE partial close recovery: original open state verified=" + restored);
            if (restored) Forget();
        }
        catch (Exception ex) { Problem("partial close recovery", ex); }
        finally { writing = false; }
    }

    internal void Release()
    {
        if (Environment.CurrentManagedThreadId != thread) return;
        try
        {
            if (!closure) return;
            if (Read(out var s, out bool open) && !open && Owns(s.Building))
            {
                bool restored = Write(s, true);
                log.LogInfo("FORGE session release verified=" + restored);
            }
            else log.LogWarning("FORGE session ended without a verified restoration; live ownership or safe roaming prerequisites were unavailable");
        }
        catch (Exception ex) { Problem("release", ex); }
        finally { Forget(); }
    }

    private void Problem(string operation, Exception ex)
    {
        var detail = operation + ": " + ex.GetType().Name + " " + ex.Message;
        if (lastProblem != detail) log.LogWarning("FORGE " + detail);
        lastProblem = detail;
    }
}
