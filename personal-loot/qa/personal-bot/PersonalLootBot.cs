using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using WuLin;
using UnityEngine;

[assembly: AssemblyVersion("0.9.3.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.personalloot","Sandbox personal loot bot","0.9.3")]
public sealed class PersonalLootBot : BasePlugin
{
    private static PersonalLootBot self;
    private static string requests;
    private static long next;
    private static bool pending;
    private static bool originallyPicked;
    private static int expectedMap;
    private static long expires;
    private Harmony hooks;

    public override void Load()
    {
        string role=Environment.UserName switch {"HeroHost"=>"Host","HeroJoin"=>"Join",_=>null};
        if(role==null || Paths.BepInExRootPath!=@"C:\HeroDual\"+role+@"\BepInEx" ||
            !File.Exists(@"C:\HeroSmoke\recovery-lab.json") || NetworkInterface.GetAllNetworkInterfaces().Any(n=>
            n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback &&
            n.GetIPProperties().UnicastAddresses.Count!=0))return;
        using var proc=System.Diagnostics.Process.GetCurrentProcess();
        if(!string.Equals(proc.MainModule.FileName,@"C:\HeroDual\"+role+@"\Wulin.exe",StringComparison.OrdinalIgnoreCase))return;
        requests=Path.Combine(Paths.BepInExRootPath,"qa-personal-"+proc.Id+".request");
        self=this;
        hooks=new Harmony("local.herosadventure.qa.personalloot");
        hooks.Patch(AccessTools.DeclaredMethod(typeof(RoamingManager),"Update",Type.EmptyTypes),
            postfix:new HarmonyMethod(typeof(PersonalLootBot),nameof(Tick)));
        Log.LogInfo("PERSONAL BOT READY pid="+proc.Id);
    }

    private static void Tick(RoamingManager __instance)
    {
        if(Environment.TickCount64<next)return;
        next=Environment.TickCount64+300;
        if(pending){
            try{FinishApproach(__instance);}catch(Exception e){pending=false;self.Log.LogWarning("PERSONAL BOT approach refused "+e);}
            return;
        }
        if(!File.Exists(requests))return;
        try{
            string command=File.ReadAllText(requests).Trim();
            string[] fields=command.Split(' ');
            File.Move(requests,requests+"."+Guid.NewGuid().ToString("N")+".consumed");
            if(fields.Length!=2 || !int.TryParse(fields[1],out int map) || (map!=1301 && map!=1400))
                throw new InvalidDataException("Expected search/save and map 1301/1400");
            if(!MapManager.HasInstance || MapManager.Instance.GetCurMapID()!=map || !__instance.player ||
                !RoamingManager.PlayerIsControlable || !RoamingManager.IsRoamingMode || RoamingManager.IsInStory ||
                GameManager.IsLoadingMap || RoamingManager.PrepareToBattle || !SaveManager.HasInstance ||
                SaveManager.Instance.IsSavingOrLoading)throw new InvalidOperationException("Inactive roaming map");
            if(fields[0]=="save"){
                if(!File.Exists(Path.Combine(Paths.BepInExRootPath,"qa-load-"+Environment.ProcessId+".request.consumed")) ||
                    SaveManager.Instance.isAskingBackup || !Directory.Exists(Path.Combine(Application.persistentDataPath,"76561197960287930","Save0")))
                    throw new InvalidOperationException("Missing isolated manual checkpoint");
                SaveManager.Instance.SaveManual(0,"Personal Loot QA",true);
                self.Log.LogInfo("PERSONAL BOT stock SaveManual requested map="+map);
                return;
            }
            if(fields[0]!="search")throw new InvalidDataException("Unknown request");
            int id=map==1301?11:6;
            var cell=map==1301?new Vector3Int(2,2,0):new Vector3Int(34,5,0);
            if(!MapManager.Instance.mMapEntityList.TryGetValue(map,out var entity))throw new InvalidOperationException("No map entity");
            var tr=entity.GetBuildingTransformBySaveID(id);
            var obj=tr?tr.GetComponent<InteractiveObject>():null;
            if(!obj || obj.SaveID!=id || obj.m_pos!=cell || !obj.gameObject.activeInHierarchy ||
                obj.name!=(map==1301?"xianglu1_2_2":"guanmu2_34_5"))throw new InvalidOperationException("Wrong native building");
            var adapter=GameUtil.GetOrCreateViewAdapator(obj.Cast<IViewElemenet>(),true)?.TryCast<ObjectViewElemenetAdapator>();
            if(adapter==null || adapter.InteractiveObject!=obj)throw new InvalidOperationException("No object adapter");
            self.Log.LogInfo($"PERSONAL BOT selecting native target map={map} building={id} grid={__instance.player.Pos} picked={MapManager.Instance.IsPicked(obj)}");
            originallyPicked=MapManager.Instance.IsPicked(obj);
            expectedMap=map;
            __instance.SetInteractiveTarget(adapter);
            pending=true;
            expires=Environment.TickCount64+20000;
        }catch(Exception e){self.Log.LogWarning("PERSONAL BOT refused "+e);}
    }
    private static void FinishApproach(RoamingManager roaming)
    {
        if(Environment.TickCount64>expires || GameManager.IsLoadingMap || !MapManager.HasInstance ||
            MapManager.Instance.GetCurMapID()!=expectedMap || !roaming.player){
            pending=false;
            self.Log.LogWarning("PERSONAL BOT approach expired or map changed");
            return;
        }
        int id=expectedMap==1301?11:6;
        if(!MapManager.Instance.mMapEntityList.TryGetValue(expectedMap,out var entity))
            throw new InvalidOperationException("Missing active map");
        var target=entity.GetBuildingTransformBySaveID(id);
        var obj=target?target.GetComponent<InteractiveObject>():null;
        if(!obj || !obj.gameObject.activeInHierarchy || obj.SaveID!=(expectedMap==1301?11:6)){
            pending=false;
            self.Log.LogWarning("PERSONAL BOT exact target missing or inactive after approach");
            return;
        }
        if(!originallyPicked && MapManager.Instance.IsPicked(obj)){pending=false;return;}
        var pos=roaming.player.Pos;
        var cell=obj.m_pos;
        if(pos.z!=cell.z || Math.Abs(pos.x-cell.x)+Math.Abs(pos.y-cell.y)!=1 ||
            !RoamingManager.PlayerIsControlable || RoamingManager.PrepareToBattle ||
            RoamingManager.IsInStory || !RoamingManager.IsRoamingMode || SaveManager.Instance.IsSavingOrLoading)return;
        var adapter=GameUtil.GetOrCreateViewAdapator(obj.Cast<IViewElemenet>(),true)?.TryCast<ObjectViewElemenetAdapator>();
        pending=false;
        if(!adapter || adapter.InteractiveObject!=obj)throw new InvalidOperationException("No matching adapter after approach");
        if(!roaming.CurrentInteractiveTarget)roaming.SetInteractiveTarget(adapter);
        if(roaming.CurrentInteractiveTarget!=adapter || (!originallyPicked && MapManager.Instance.IsPicked(obj))){
            self.Log.LogWarning("PERSONAL BOT cached target differs or interaction already completed");
            return;
        }
        self.Log.LogInfo($"PERSONAL BOT dispatch native InteractiveWithCachedTarget map={expectedMap} building={obj.SaveID} grid={pos}");
        roaming.InteractiveWithCachedTarget();
    }
    public override bool Unload(){hooks?.UnpatchSelf();return true;}
}
