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

[BepInPlugin("local.herosadventure.qa.forgeobserver","Forge QA Observer","0.9.0")]
public sealed class ForgeObserver : BasePlugin
{
    private static ForgeObserver plugin;
    private static string folder, previous, lastDoor;
    private static string lastPose, capturedPose;
    private static float poseSince;
    private static readonly Vector3Int passage=new Vector3Int(23,25,0);
    private static int pid, shots;
    private static float next;
    private Harmony hooks;

    public override void Load()
    {
        var user=Environment.UserName;
        if(user!="HeroHost" && user!="HeroJoin") return;
        var role=user.Substring(4);
        if(!string.Equals(Path.GetFullPath(Paths.BepInExRootPath),@"C:\HeroDual\"+role+@"\BepInEx",StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(@"C:\HeroSmoke\observer-sha256.txt") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0)) return;
        plugin=this;
        using(var proc=Process.GetCurrentProcess()) pid=proc.Id;
        folder=Path.Combine(Paths.BepInExRootPath,"coop-diagnostics","character-qa");
        Directory.CreateDirectory(folder);
        hooks=new Harmony("local.herosadventure.qa.forgeobserver");
        var update=AccessTools.DeclaredMethod(typeof(RoamingManager),"Update",Type.EmptyTypes);
        if(update==null) throw new MissingMethodException("RoamingManager.Update");
        var observe=new HarmonyMethod(typeof(ForgeObserver),nameof(Observe));
        observe.after=new[]{"local.herosadventure.coop.sharedforge"};
        hooks.Patch(update,postfix:observe);
        Log.LogInfo($"FORGE QA READY pid={pid} role={role} readonly=true");
    }

    private static void Changed(string key,string evidence)
    {
        if(previous==key) return;
        previous=key;
        plugin.Log.LogInfo($"FORGE QA STATE utc={DateTime.UtcNow:o} pid={pid} frame={Time.frameCount} {evidence}");
    }

    private static void Observe(RoamingManager __instance)
    {
        if(Time.unscaledTime<next) return;
        next=Time.unscaledTime+0.25f;
        try
        {
            var player=__instance.player;
            if(GameManager.IsLoadingMap || !RoamingManager.IsRoamingMode || !player || !MapManager.HasInstance)
            {
                Changed("inactive","roaming=false"); lastDoor=null; return;
            }
            var map=MapManager.Instance;
            int id=map.GetCurMapID();
            string location=$"map={id} playerGrid={player.Pos}";
            if(id!=1100) {Changed("map="+id,location); lastDoor=null; return;}
            if(map.mMapEntityList==null || !map.mMapEntityList.ContainsKey(id))
            {Changed("entity unavailable",location+" entity=unavailable");return;}
            var entity=map.mMapEntityList[id];
            var obj=entity.GetBuildingTransformBySaveID(116);
            if(!obj){Changed("object unavailable",location+" building=unavailable");return;}
            var door=obj.GetComponent<DoorObject>();
            var building=obj.GetComponent<InteractiveObject>();
            var closed=obj.Find("View");
            var opened=obj.Find("View_Open");
            if(!door || !building || door.SaveID!=117 || building.SaveID!=116 ||
                obj.name!="DOOR_4_23_25" || !closed || !opened)
            {Changed("identity mismatch",location+$" identity=mismatch name={obj.name} building={(building?building.SaveID:0)} door={(door?door.SaveID:0)}");return;}
            bool blocked=map.IsBlock(passage);
            string saved="unavailable";
            var holder=map.dataContainer;
            if(holder!=null && holder.isInited && holder.initedObject?.MapDataList!=null &&
                holder.initedObject.MapDataList.TryGetValue(id,out var mapRecord) && mapRecord!=null)
            {
                var list=mapRecord.DoorList;
                if(list!=null && list.TryGetValue(117,out var record) && record!=null) saved=record.Open.ToString();
            }
            string state=$"open={door.Open} viewClosed={closed.gameObject.activeInHierarchy} viewOpen={opened.gameObject.activeInHierarchy} blocked={blocked} savedOpen={saved}";
            string key=location+" "+state;
            if(key!=lastPose){lastPose=key;poseSince=Time.unscaledTime;}
            bool nearby=Math.Abs(player.Pos.x-23)+Math.Abs(player.Pos.y-25)<=3;
            bool captureStanding=nearby && key!=capturedPose && Time.unscaledTime-poseSince>=0.65f;
            if(key==previous && lastDoor==state && !captureStanding) return;
            var world=map.CellToWorld(passage,Vector2.zero);
            var active=door.Open?opened:closed;
            var renderer=active.GetComponentInChildren<SpriteRenderer>();
            var art=renderer ? renderer.bounds.center : world;
            Camera selected=null;
            foreach(var camera in Camera.allCameras)
            {
                if(!camera.isActiveAndEnabled || camera.targetTexture ||
                    (renderer && (camera.cullingMask & (1<<renderer.gameObject.layer))==0)) continue;
                var p=camera.WorldToViewportPoint(player.transform.position);
                if(p.z<camera.nearClipPlane || p.z>camera.farClipPlane || p.x<0 || p.x>1 || p.y<0 || p.y>1) continue;
                if(!selected || camera.depth<selected.depth) selected=camera;
            }
            string cameraInfo=selected
                ? $"camera={selected.GetInstanceID()} passageScreen={selected.WorldToScreenPoint(world)} artScreen={selected.WorldToScreenPoint(art)} playerScreen={selected.WorldToScreenPoint(player.transform.position)}"
                : "camera=unavailable";
            if(selected && renderer)
            {
                var bounds=renderer.bounds;
                cameraInfo+=$" artMinScreen={selected.WorldToScreenPoint(bounds.min)} artMaxScreen={selected.WorldToScreenPoint(bounds.max)}";
            }
            string shot="none";
            var point=selected?selected.WorldToViewportPoint(art):default;
            if(selected && point.x>=0 && point.x<=1 && point.y>=0 && point.y<=1 &&
                point.z>=selected.nearClipPlane && point.z<=selected.farClipPlane && (lastDoor!=state || captureStanding) && shots<60)
            {
                shot=$"forge-{pid}-{++shots:D2}-{Time.frameCount}.png";
                ScreenCapture.CaptureScreenshot(Path.Combine(folder,shot));
                lastDoor=state;
                if(captureStanding) capturedPose=key;
                previous=null;
            }
            Changed(key,$"{location} building={building.SaveID} door={door.SaveID} object={obj.GetInstanceID()} passage={passage} {state} world={world} {cameraInfo} resolution=({Screen.width},{Screen.height}) shot={shot}");
        }
        catch(Exception e){Changed("error="+e.GetType().FullName+e.Message,"observationError="+e);}
    }
    public override bool Unload(){hooks?.UnpatchSelf(); return true;}
}
