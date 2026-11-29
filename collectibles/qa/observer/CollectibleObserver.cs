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

[assembly: AssemblyVersion("0.9.1.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.collectibleobserver", "Collectible test observer", "0.9.1")]
public sealed class CollectibleObserver : BasePlugin
{
        private static int MapId, Building, Item, Quantity, CellX, CellY;
    private static string ObjectName;
    private static void Select(int map) {
        MapId=map;
        if(map==1301){Building=11;Item=23204;Quantity=2;CellX=2;CellY=2;ObjectName="xianglu1_2_2";}
        else if(map==1400){Building=6;Item=27103;Quantity=1;CellX=34;CellY=5;ObjectName="guanmu2_34_5";}
        else{Building=0;Item=0;Quantity=0;ObjectName="";}
    }
    private static CollectibleObserver plugin;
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
            !File.Exists(@"C:\HeroSmoke\collectible-lab.json") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0)) return;
        plugin = this;
        using (var process = Process.GetCurrentProcess()) pid = process.Id;
        hooks = new Harmony("local.herosadventure.qa.collectibleobserver");
        hooks.Patch(AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(CollectibleObserver), nameof(Tick)));
        hooks.Patch(AccessTools.DeclaredMethod(typeof(MapManager), "PickHiddenItem", new[]{typeof(InteractiveObject)}),
            prefix: new HarmonyMethod(typeof(CollectibleObserver), nameof(BeforePick)),
            postfix: new HarmonyMethod(typeof(CollectibleObserver), nameof(AfterPick)));
        Log.LogInfo($"COLLECTIBLE QA ready pid={pid} map={MapId} building={Building} item={Item}");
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
        obj && obj.SaveID == Building && obj.name == ObjectName &&
        obj.m_pos == new Vector3Int(CellX, CellY, 0) && obj.HiddenItems?.Count == 1 &&
        obj.HiddenItems[0].TempID == Item && obj.HiddenItems[0].Num == Quantity;

    private static void Boundary(MapManager map, InteractiveObject obj, string phase)
    {
        try
        {
            if (!map) return; Select(map.GetCurMapID()); if (Item!=0 && Matches(obj))
                plugin.Log.LogInfo($"COLLECTIBLE QA {phase} pid={pid} frame={Time.frameCount} map={MapId} building={Building} item={Item} count={Count()} picked={Record(map)}");
            if (phase=="after-mark" && Item!=0 && Matches(obj) && Record(map)=="True") CheckCut(map);
        }
        catch (Exception e) { plugin.Log.LogWarning($"COLLECTIBLE QA boundary read failed: {e.Message}"); }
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
            int id = map.GetCurMapID(); Select(id); if (Item==0) return;
            var bag=PlayerTeamManager.Instance.TeamInventory; string state = $"map={id} grid={player.Pos} item={Item} count={Count()} story={RoamingManager.IsInStory} control={RoamingManager.PlayerIsControlable}";
            Transform target = null;
            if (id == MapId)
            {
                var entities = map.mMapEntityList;
                if (entities != null && entities.TryGetValue(id, out var entity) && entity != null)
                    target = entity.GetBuildingTransformBySaveID(Building);
                var obj = target ? target.GetComponent<InteractiveObject>() : null;
                state += $" building={Building} name={(obj ? obj.name : "unavailable")} exact={Matches(obj)} picked={Record(map)} pills={bag.GetItemCountById(23204)} centipedes={bag.GetItemCountById(27103)}";
            }
                        string pending=Path.Combine(Paths.BepInExRootPath,"collectible-qa.action");
            bool force=File.Exists(pending);
            if(force){
                string[] action=File.ReadAllText(pending).Trim().Split(' ');
                File.Delete(pending);
                if(action.Length>=2 && action[1]==pid.ToString()){
                    if(action[0]=="walk" && action.Length==4 && id==1400 && RoamingManager.PlayerIsControlable && !RoamingManager.IsInStory){
                        int x=int.Parse(action[2]), y=int.Parse(action[3]);
                        if(x>=0 && x<=40 && y>=0 && y<=40){
                            plugin.Log.LogInfo($"COLLECTIBLE QA stock-walk pid={pid} map={id} from={player.Pos} destination=({x},{y})");
                            __instance.PlayerMoveTo(new Vector3Int(x,y,0), false);
                        }
                    }
                    if(action[0]=="snapshot" && action.Length==3 && int.TryParse(action[2],out int tag)){
                        string image=Path.Combine(Paths.BepInExRootPath,$"collectible-qa-{tag:D3}-{pid}.png");
                        ScreenCapture.CaptureScreenshot(image);
                    }
                }
            }
            if (state == previous && !force) return;
            previous = state;
            plugin.Log.LogInfo($"COLLECTIBLE QA state utc={DateTime.UtcNow:o} pid={pid} frame={Time.frameCount} {state} {(target ? Projection(target,player) : "")}");
        }
        catch (Exception e)
        {
            string error = e.GetType().Name + " " + e.Message;
            if (previous != error) plugin.Log.LogWarning("COLLECTIBLE QA read failed: " + error);
            previous = error;
        }
    }
    private static void CheckCut(MapManager map){
        string arm=Path.Combine(Paths.BepInExRootPath,"collectible-qa.cut");
        if(!File.Exists(arm))return;
        string[] f=File.ReadAllText(arm).Trim().Split(' ');
        using var p=Process.GetCurrentProcess();
        if(f.Length!=4 || f[0]!=pid.ToString() || f[1]!=MapId.ToString() || f[2]!=Building.ToString() ||
           f[3]!=Count() || p.MainModule.FileName!=@"C:\HeroDual\"+Environment.UserName.Substring(4)+@"\Wulin.exe")return;
        File.Delete(arm);
        string evidence=Path.Combine(Paths.BepInExRootPath,"collectible-qa.cut-"+pid+".txt");
        using(var outFile=new FileStream(evidence,FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,FileOptions.WriteThrough)){
            var bytes=System.Text.Encoding.UTF8.GetBytes($"after-original-native-mark-before-return utc={DateTime.UtcNow:o} pid={pid} frame={Time.frameCount} map={MapId} building={Building} item={Item} count={Count()} picked={Record(map)}");
            outFile.Write(bytes,0,bytes.Length); outFile.Flush(true);
        }
        p.Kill();
    }

    public override bool Unload() { hooks?.UnpatchSelf(); return true; }
}
