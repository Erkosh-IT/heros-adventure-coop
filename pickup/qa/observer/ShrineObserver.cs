using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using WuLin;

[assembly: AssemblyVersion("0.9.0.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.shrineobserver", "Shrine pickup observer", "0.9.0")]
public sealed class ShrineObserver : BasePlugin
{
    private const int MapId = 1301, Building = 11, Item = 23204;
    private static ShrineObserver plugin;
    private static int pid;
    private static string previous;
    private static float next;
    private Harmony hooks;

    public override void Load()
    {
        string user = Environment.UserName;
        if (user != "HeroHost" && user != "HeroJoin") return;
        string expected = @"C:\HeroDual\" + user.Substring(4) + @"\BepInEx";
        if (!string.Equals(Paths.BepInExRootPath, expected, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(@"C:\HeroSmoke\pickup-observer-sha256.txt") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0)) return;
        plugin = this;
        using (var process = Process.GetCurrentProcess()) pid = process.Id;
        hooks = new Harmony("local.herosadventure.qa.shrineobserver");
        hooks.Patch(AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(ShrineObserver), nameof(Tick)));
        hooks.Patch(AccessTools.DeclaredMethod(typeof(MapManager), "PickHiddenItem", new[]{typeof(InteractiveObject)}),
            prefix: new HarmonyMethod(typeof(ShrineObserver), nameof(BeforePick)),
            postfix: new HarmonyMethod(typeof(ShrineObserver), nameof(AfterPick)));
        Log.LogInfo($"SHRINE QA ready pid={pid} map={MapId} building={Building} item={Item}");
    }

    private static string Count()
    {
        if (!PlayerTeamManager.HasInstance) return "unknown";
        var pack = PlayerTeamManager.Instance.TeamInventory;
        return pack == null ? "unknown" : pack.GetItemCountById(Item).ToString();
    }

    private static string Record(MapManager map)
    {
        var container = map.dataContainer;
        var maps = container != null && container.isInited ? container.initedObject?.MapDataList : null;
        if (maps == null || !maps.TryGetValue(MapId, out var level) || level?.BuildingList == null ||
            !level.BuildingList.TryGetValue(Building, out var record) || record == null) return "missing";
        return record.HiddenItemsPicked.ToString();
    }

    private static bool Matches(InteractiveObject obj) =>
        obj && obj.SaveID == Building && obj.name == "xianglu1_2_2" &&
        obj.m_pos == new Vector3Int(2, 2, 0) && obj.HiddenItems?.Count == 1 &&
        obj.HiddenItems[0].TempID == Item && obj.HiddenItems[0].Num == 2;

    private static void Boundary(MapManager map, InteractiveObject obj, string phase)
    {
        try
        {
            if (map && map.GetCurMapID() == MapId && Matches(obj))
                plugin.Log.LogInfo($"SHRINE QA {phase} pid={pid} frame={Time.frameCount} map={MapId} building={Building} item={Item} count={Count()} picked={Record(map)}");
        }
        catch (Exception e) { plugin.Log.LogWarning($"SHRINE QA boundary read failed: {e.Message}"); }
    }
    private static void BeforePick(MapManager __instance, InteractiveObject __0) => Boundary(__instance,__0,"before-mark");
    private static void AfterPick(MapManager __instance, InteractiveObject __0) => Boundary(__instance,__0,"after-mark");

    private static string Projection(Transform target, Player player)
    {
        Camera best = null;
        foreach (var cam in Camera.allCameras)
        {
            if (!cam.isActiveAndEnabled || cam.targetTexture ||
                (cam.cullingMask & (1 << player.gameObject.layer)) == 0) continue;
            var p = cam.WorldToViewportPoint(player.transform.position);
            if (p.z < cam.nearClipPlane || p.z > cam.farClipPlane || p.x < 0 || p.x > 1 || p.y < 0 || p.y > 1) continue;
            if (!best || cam.depth < best.depth) best = cam;
        }
        if (!best) return "camera=unavailable";
        var renderer = target.GetComponentInChildren<SpriteRenderer>();
        var screen = best.WorldToScreenPoint(renderer ? renderer.bounds.center : target.position);
        return $"camera={best.name} screen={screen} topLeft=({Mathf.RoundToInt(screen.x)},{Screen.height-1-Mathf.RoundToInt(screen.y)}) dimensions={Screen.width}x{Screen.height}";
    }

    private static void Tick(RoamingManager __instance)
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.3f;
        try
        {
            var player = __instance.player;
            if (!player || !MapManager.HasInstance || GameManager.IsLoadingMap) return;
            var map = MapManager.Instance;
            int id = map.GetCurMapID();
            string state = $"map={id} grid={player.Pos} item={Item} count={Count()} story={RoamingManager.IsInStory} control={RoamingManager.PlayerIsControlable}";
            Transform target = null;
            if (id == MapId)
            {
                var entities = map.mMapEntityList;
                if (entities != null && entities.TryGetValue(id, out var entity) && entity != null)
                    target = entity.GetBuildingTransformBySaveID(Building);
                var obj = target ? target.GetComponent<InteractiveObject>() : null;
                state += $" building={Building} name={(obj ? obj.name : "unavailable")} exact={Matches(obj)} picked={Record(map)}";
            }
            if (state == previous) return;
            previous = state;
            plugin.Log.LogInfo($"SHRINE QA state utc={DateTime.UtcNow:o} pid={pid} frame={Time.frameCount} {state} {(target ? Projection(target,player) : "")}");
        }
        catch (Exception e)
        {
            string error = e.GetType().Name + " " + e.Message;
            if (previous != error) plugin.Log.LogWarning("SHRINE QA read failed: " + error);
            previous = error;
        }
    }
    public override bool Unload() { hooks?.UnpatchSelf(); return true; }
}
