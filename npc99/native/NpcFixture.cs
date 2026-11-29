using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using BepInEx.Logging;
using HarmonyLib;
using WuLin;

namespace HerosAdventureCoop.QA;

// Disposable guest transport to the authored village-house arrival. No spawned actor,
// clock advance, quest flag, inventory grant, save action or fake dialogue.
internal static class NpcFixture
{
    private const int WoodcutterHouse=1107;
    private static readonly System.Collections.Generic.HashSet<int> visited=new();
    private static bool stepping, loaded;
    private static int destination;
    internal static bool IsHouse(int map)=>(map>=1101 && map<=1108) || map==20310;
    private static int[] Arrival(int map)=>map switch {
        20310=>new[]{20310,5,0},1101=>new[]{1101,0,5},1102=>new[]{1102,2,8},1103=>new[]{1103,3,0},1104=>new[]{1104,0,4},
        1105=>new[]{1105,5,0},1106=>new[]{1106,0,3},1107=>new[]{1107,0,3},1108=>new[]{1108,3,0},
        _=>throw new ArgumentOutOfRangeException(nameof(map))
    };
    internal static bool Ordinary(GameCharacterInstance c)
    {
        var data=c?.Templete;
        return data!=null && !c.IsMainCharacter && data.NpcType.ToString()=="Neutual" && string.IsNullOrEmpty(data.InteractiveGraph);
    }
    private static ManualLogSource log;
    internal static void Install(Harmony h, ManualLogSource logger)
    {
        log=logger;
        var target=AccessTools.DeclaredMethod(typeof(GameManager),"LoadMap",new[]{typeof(int),typeof(bool),typeof(bool)});
        h.Patch(target,prefix:new HarmonyMethod(typeof(NpcFixture),nameof(OnMapLoad)));
    }
    private static void OnMapLoad(int __0,bool __1,ref bool __2)
    {
        if(!stepping || __0!=destination || __1)return;
        __2=false; // Disable the native first-exploration XP grant in this QA-only transfer.
        loaded=true;
        log.LogInfo($"NPC99 fixture LoadMap destination={destination} battle=False exploreXP=False");
    }
    internal static void Enter()=>Enter(WoodcutterHouse);
    internal static void Enter(int map)
    {
        var arrival=Arrival(map);
        if(visited.Contains(map) || visited.Count>=3 || Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE")=="1" ||
           !Directory.Exists(@"C:\HeroSmoke") ||
           NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
               n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0))
            throw new InvalidOperationException("Expected unused offline disposable guest");
        if(!RoamingManager.HasInstance || !MapManager.HasInstance || !SaveManager.HasInstance ||
           SaveManager.Instance.IsSavingOrLoading || GameManager.IsLoadingMap ||
           RoamingManager.IsTeleporting || RoamingManager.IsInStory || RoamingManager.PrepareToBattle ||
           !RoamingManager.IsRoamingMode || !RoamingManager.PlayerIsControlable ||
           (MapManager.Instance.GetCurMapID()!=1301 && !IsHouse(MapManager.Instance.GetCurMapID())) ||
           (InteractiveUi.HasInstance() && InteractiveUi.IsActive()) ||
           (NpcBigTalk.HasInstance() && NpcBigTalk.IsShowing()))
            throw new InvalidOperationException("Fixture requires controllable temple roaming with no active dialogue");
        var r=RoamingManager.Instance;
        if(!r.player || !r.player.gameObject.activeInHierarchy)throw new InvalidOperationException("No local actor");
        if(map==MapManager.Instance.GetCurMapID())throw new InvalidOperationException("Already on fixture map");
        if(map!=WoodcutterHouse){
            bool present=false;
            var roster=GameCharacterManager.Instance.GetAllCharacters();
            while(roster.MoveNext()){var c=roster.Current;if(c!=null && c.CurMapId==map && (map!=20310 || c.TempleteUid==20047) && Ordinary(c)){present=true;break;}}
            if(!present)throw new InvalidOperationException("No recorded neutral resident on requested fixture map");
        }
        visited.Add(map);destination=map;loaded=false;
        var stock=r.StartTeleportInternal(arrival,false);
        if(stock==null)throw new InvalidOperationException("Missing stock map coroutine");
        log.LogInfo($"NPC99 fixture requested from={MapManager.Instance.GetCurMapID()} to={map} arrival={arrival[1]},{arrival[2]}");
        BepInEx.Unity.IL2CPP.Utils.MonoBehaviourExtensions.StartCoroutine(r,Drive(stock));
    }
    private static IEnumerator Drive(Il2CppSystem.Collections.IEnumerator stock)
    {
        while(true)
        {
            bool more;
            stepping=true;
            try{more=stock.MoveNext();}finally{stepping=false;}
            if(!more)break;
            yield return stock.Current;
        }
        if(!loaded)log.LogError("NPC99 fixture did not observe expected native LoadMap");
    }
}
