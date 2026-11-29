using System;
using System.Collections.Generic;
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
using WuLin.StateMachine;

[assembly: AssemblyVersion("0.9.0.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.shrineeligibility","Shrine eligibility probe","0.9.0")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class ShrineEligibility : BasePlugin
{
    private static ShrineEligibility self;
    private static int pid,loadThread,callbacks;
    private static float next;
    private static string last;
    private Harmony hooks;
    public override void Load()
    {
        string account=Environment.UserName;
        if(account!="HeroHost" && account!="HeroJoin")return;
        string dir=@"C:\HeroDual\"+account.Substring(4)+@"\BepInEx";
        if(!string.Equals(Paths.BepInExRootPath,dir,StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(@"C:\HeroSmoke\qa-probe\probe-pin.txt") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0))return;
        self=this;loadThread=Environment.CurrentManagedThreadId;
        using(var process=Process.GetCurrentProcess())pid=process.Id;
        hooks=new Harmony("local.herosadventure.qa.shrineeligibility");
        var args=new[]{typeof(StateMachineDataContainer)};
        var ordinary=AccessTools.DeclaredMethod(typeof(StartInteractiveWithObject),"InvokeAction",args);
        var alternate=AccessTools.DeclaredMethod(typeof(StartInteractiveWithObjectActionNode),"InvokeAction",args);
        var update=AccessTools.DeclaredMethod(typeof(RoamingManager),"Update",Type.EmptyTypes);
        if(ordinary==null || alternate==null || update==null)throw new MissingMethodException("Expected native observation entry points");
        HarmonyMethod Before(string name)=>new HarmonyMethod(typeof(ShrineEligibility),name)
            {priority=Priority.First,before=new[]{"local.herosadventure.coop.shrine"}};
        hooks.Patch(ordinary,prefix:Before(nameof(Ordinary)));
        hooks.Patch(alternate,prefix:Before(nameof(Alternate)));
        hooks.Patch(update,postfix:new HarmonyMethod(typeof(ShrineEligibility),nameof(Tick)));
        Log.LogInfo($"SHRINE PROBE ready pid={pid} role={account} loadThread={loadThread} mode=read-only");
    }
    private static void Ordinary(StartInteractiveWithObject __instance,StateMachineDataContainer __0) =>
        Action("ordinary",__instance.interactiveType.ToString(),(int)__instance.interactiveType,__0);
    private static void Alternate(StartInteractiveWithObjectActionNode __instance,StateMachineDataContainer __0) =>
        Action("alternate",__instance.interactiveType.ToString(),(int)__instance.interactiveType,__0);
    private static void Action(string node,string kind,int value,StateMachineDataContainer ctx)
    {
        try
        {
            if(callbacks>=192 || !MapManager.HasInstance || MapManager.Instance.GetCurMapID()!=1301)return;
            callbacks++;
            var key=StateMachineDataTypes.Interactive_OnObjectSet;
            var data=ctx?.GetData<InteractiveObjectStateMachineData>(key);
            var actual=data?.interactiveObject;
            var map=MapManager.Instance;
            var ent=map.mMapEntityList;
            var located=ent!=null && ent.TryGetValue(1301,out var e) && e!=null ? e.GetBuildingTransformBySaveID(11) : null;
            var expected=located?located.GetComponent<InteractiveObject>():null;
            self.Log.LogInfo($"SHRINE PROBE action pid={pid} frame={Time.frameCount} node={node} interactiveType={kind} value={value} "+
                $"key={(int)key} context={ctx!=null} data={data!=null} building={(actual?actual.SaveID:-1)} name={(actual?actual.name:"missing")} "+
                $"exact={(actual && expected && actual==expected)} isChest={data?.isChest} couldOpenNoCost={data?.couldOpenNoCost} "+
                Survey(RoamingManager.HasInstance?RoamingManager.Instance:null));
        }catch(Exception e){self.Log.LogWarning($"SHRINE PROBE action-read-error pid={pid} node={node} interactiveType={kind} error={e.GetType().Name}: {e.Message}");}
    }
    private static void Tick(RoamingManager __instance)
    {
        if(Time.unscaledTime<next)return;
        next=Time.unscaledTime+0.35f;
        string row;
        try{row=Survey(__instance);}
        catch(Exception e){row="readError="+e.GetType().Name+" "+e.Message;}
        if(row!=last){last=row;self.Log.LogInfo($"SHRINE PROBE state pid={pid} frame={Time.frameCount} {row}");}
    }
    private static string Survey(RoamingManager roam)
    {
        var fails=new List<string>();
        void Check(bool pass,string label){if(!pass)fails.Add(label);}
        string Finish(string details)=>details+" readFailures="+(fails.Count==0?"none":string.Join(",",fails));
        bool sameThread=Environment.CurrentManagedThreadId==loadThread;
        bool loading=GameManager.IsLoadingMap, roaming=RoamingManager.IsRoamingMode,story=RoamingManager.IsInStory,battle=RoamingManager.PrepareToBattle;
        Check(sameThread,"thread");Check(roam,"roam-instance");Check(!loading,"loading");Check(roaming,"roaming-mode");
        Check(!story,"story");Check(!battle,"battle");Check(MapManager.HasInstance,"map-instance");Check(PlayerTeamManager.HasInstance,"team-instance");
        string text=$"sameThread={sameThread} loading={loading} roaming={roaming} story={story} battle={battle}";
        if(!roam || loading || !MapManager.HasInstance)return Finish(text);
        var map=MapManager.Instance;var player=roam.player;
        int mapId=map?map.GetCurMapID():0;
        text+=$" map={mapId}";
        Check(player,"player");Check(player && player.gameObject.activeInHierarchy,"player-active");Check(mapId==1301,"shrine-map");
        if(!player || mapId!=1301)return Finish(text);
        var p=player.Pos;int scene=player.gameObject.scene.handle;
        text+=$" playerScene={scene} grid={p} adjacent={(p.z==0 && Math.Abs(p.x-2)+Math.Abs(p.y-2)==1)}";
        var entities=map.mMapEntityList;
        if(entities==null || !entities.TryGetValue(1301,out var ent) || ent==null){Check(false,"entity");return Finish(text);}
        Check(ent.mMapID==1301,"entity-id");Check(ent.objMap,"entity-root");
        var tr=ent.GetBuildingTransformBySaveID(11);
        if(!tr){Check(false,"building-transform");return Finish(text);}
        var root=ent.objMap;bool child=root && tr.IsChildOf(root.transform);
        int targetScene=tr.gameObject.scene.handle;
        string parent=tr.parent?tr.parent.name:"missing";
        text+=$" entity={ent.mMapID} root={(root?root.name:"missing")} rootScene={(root?root.scene.handle:-1)} "+
            $"stove={tr.name} stoveScene={targetScene} parent={parent} isChildOfRoot={child} active={tr.gameObject.activeInHierarchy}";
        Check(tr.name=="xianglu1_2_2","name");Check(parent=="Building","parent");Check(child,"map-lineage");
        Check(tr.gameObject.activeInHierarchy,"building-active");Check(scene==targetScene,"same-player-scene");
        var b=tr.GetComponent<InteractiveObject>();
        if(!b){Check(false,"interactive-component");return Finish(text);}
        int hidden=b.HiddenItems?.Count??-1,terms=b.OpenCondition?.Count??0;
        bool storyTag=!string.IsNullOrEmpty(b.StoryTag);
        text+=$" building={b.SaveID} cell={b.m_pos} clickType={(int)b.clickType} buildingType={(int)b.buildingType} "+
            $"ownerPerson={b.isOwnerPerson} npc={b.BelongNpcID} faction={b.FactionID} storyTagPresent={storyTag} terms={terms} hidden={hidden}";
        Check(b.SaveID==11,"building-id");Check(b.m_pos==new Vector3Int(2,2,0),"cell");Check((int)b.clickType==1,"click-type");
        Check((int)b.buildingType==1,"building-type");Check(!b.isOwnerPerson,"owner");Check(b.BelongNpcID==0,"npc");
        Check(b.FactionID==-1,"faction");Check(!storyTag,"story-tag");Check(terms==0,"open-condition");Check(hidden==1,"hidden-count");
        if(hidden==1){
            var item=b.HiddenItems[0];Check(item!=null,"pack-entry");
            if(item!=null){text+=$" itemType={(int)item.Type} itemId={item.TempID} qty={item.Num}";
                Check((int)item.Type==0,"item-type");Check(item.TempID==23204,"item-id");Check(item.Num==2,"quantity");}
        }
        var c=map.dataContainer;var maps=c!=null && c.isInited?c.initedObject?.MapDataList:null;
        if(maps!=null && maps.TryGetValue(1301,out var level) && level?.BuildingList!=null &&
            level.BuildingList.TryGetValue(11,out var record) && record!=null){
            bool picked=map.IsPicked(b);text+=$" recordPicked={record.HiddenItemsPicked} isPicked={picked}";
            Check(record.HiddenItemsPicked==picked,"picked-readback");
        }else{Check(false,"native-record");text+=" recordPicked=missing";}
        var pack=PlayerTeamManager.HasInstance?PlayerTeamManager.Instance.TeamInventory:null;
        int count=pack==null?-1:pack.GetItemCountById(23204);
        Check(count>=0,"inventory-readback");text+=" count="+count;
        return Finish(text);
    }
    public override bool Unload(){hooks?.UnpatchSelf();return true;}
}
