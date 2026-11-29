using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.stash98","Playable stash test actions","0.9.8")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class StashActions : BasePlugin
{
    private static string root, role, token, campaign, pin, inbox, marker;
    private static Type panel;
    private static ManualLogSource logger;
    private static long next, due;
    private static string action, nonce;
    private static int qty;
    private static long expires;

    public override void Load()
    {
        role=Environment.UserName switch {"HeroHost"=>"Host","HeroJoin"=>"Join",_=>null};
        if(role==null)return;
        string game=@"C:\HeroDual\"+role;
        using var self=Process.GetCurrentProcess();
        if(!string.Equals(self.MainModule.FileName,game+@"\Wulin.exe",StringComparison.OrdinalIgnoreCase) ||
            Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT")!=@"C:\Users\Hero"+role ||
            !string.Equals(Paths.BepInExRootPath,game+@"\BepInEx",StringComparison.OrdinalIgnoreCase))return;
        bool desktop=Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE")=="1";
        if(!desktop && NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
            n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0))return;
        string manifest=(desktop?@"C:\HeroDual\Control":@"C:\HeroSmoke")+@"\qa98.json";
        if(!File.Exists(manifest))return;
        using var lab=JsonDocument.Parse(File.ReadAllText(manifest));
        var assembly=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics");
        if(assembly.GetName().Version!=new Version(0,9,9,0))return;
        pin=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location)));
        if(pin!=lab.RootElement.GetProperty("Candidate").GetString() ||
           Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(StashActions).Assembly.Location)))!=lab.RootElement.GetProperty("Adapter").GetString()) return;
        string[] lines=File.ReadAllLines(Path.Combine(Paths.ConfigPath,"local.herosadventure.coop.diagnostics.cfg"));
        string Cfg(string key)=>lines.Single(l=>l.StartsWith(key+" = ",StringComparison.Ordinal)).Substring(key.Length+3).Trim();
        if(Cfg("IPv4")!="127.0.0.1" || Cfg("Mode")!=role)return;
        token=Cfg("SessionToken");
        if(Convert.FromHexString(token).Length!=16)return;
        campaign=Guid.Parse(Cfg("CampaignId")).ToString("N");
        panel=assembly.GetType("HerosAdventureCoop.StashPanel",true);
        root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA98");
        if(Path.GetFullPath(root)!=@"C:\Users\Hero"+role+@"\AppData\Local\HeroCoopQA98")return;
        Directory.CreateDirectory(root);
        if(File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))return;
        inbox=Path.Combine(root,"action-"+self.Id+".request");
        marker=Path.Combine(root,"qa-load-"+self.Id+".request");
        logger=Log;
        StockDialogs.Install(Log,marker);
        new Harmony("local.herosadventure.qa.stash98").Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
            postfix:new HarmonyMethod(typeof(StashActions),nameof(Tick)));
        logger.LogInfo($"STASH98 QA READY pid={self.Id} role={role} campaign={campaign} candidate={pin}");
    }

    private static void ReadRequest()
    {
        if(!File.Exists(inbox))return;
        var file=new FileInfo(inbox);
        if(file.Length>512 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Unexpected request file");
        var parts=File.ReadAllLines(inbox);
        if(parts.Length!=2)throw new InvalidDataException("Request format");
        var p=parts[0].Split('/');
        if(p.Length!=9 || p[0]!="stash98" || p[1]!=role || p[2]!=campaign || p[3]!=pin || p[4]!=Environment.ProcessId.ToString() ||
           !Guid.TryParseExact(p[5],"N",out var id) || id==Guid.Empty || !long.TryParse(p[6],out expires) ||
           expires<=DateTime.UtcNow.Ticks || expires>DateTime.UtcNow.AddMinutes(4).Ticks ||
           p[7] is not ("load" or "open" or "close" or "snapshot" or "deposit" or "withdraw") || !int.TryParse(p[8],out qty) || qty<1 || qty>99 ||
           !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(parts[1]),HMACSHA256.HashData(Convert.FromHexString(token),Encoding.ASCII.GetBytes(parts[0]))))
            throw new InvalidDataException("Invalid test request");
        File.Move(inbox,Path.Combine(root,p[5]+".claimed"));
        nonce=p[5]; action=p[7]; due=0;
        if(action=="load")File.WriteAllText(marker,"1301");
    }

    private static void UI(string method,params object[] args)=>panel.GetMethod(method,BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public).Invoke(null,args);

    private static void Tick()
    {
        if(Environment.TickCount64<next)return;
        next=Environment.TickCount64+150;
        try
        {
            if(action==null)ReadRequest();
            if(action==null)return;
            if(DateTime.UtcNow.Ticks>expires)throw new TimeoutException("Action expired");
            bool roaming=RoamingManager.IsRoamingMode && RoamingManager.PlayerIsControlable && !RoamingManager.IsInStory &&
                !RoamingManager.PrepareToBattle && !GameManager.IsLoadingMap && MapManager.HasInstance && PlayerTeamManager.HasInstance &&
                SaveManager.HasInstance && !SaveManager.Instance.IsSavingOrLoading;
            if(action=="load" && !roaming){
                if(File.Exists(marker) && GameManager.IsMainMenu() && !GameManager.IsLoadingMap && SaveManager.HasInstance &&
                   !SaveManager.Instance.isAskingBackup && !SaveManager.Instance.IsSavingOrLoading){
                    var list=SaveManager.Instance.manualSaveDataInfos; SaveManager.SaveDataInfo target=null;
                    if(list==null)return;
                    for(int i=0;i<list.Count;i++){
                        var s=list[i]; if(s==null || !s.isValid || s.saveIndex!=0 || s.FullPath!="Save0" || s.mapId!=1301)continue;
                        if(target!=null)throw new InvalidDataException("Ambiguous native save");
                        target=s;
                    }
                    if(target!=null){File.Move(marker,marker+".consumed");GameManager.LoadGame(target);}
                }
                return;
            }
            if(!roaming || MapManager.Instance.GetCurMapID()!=1301)return;
            if(due==0){
                switch(action){
                case "open": UI("Open"); UI("SelectPill"); break;
                case "close": UI("Close"); break;
                case "deposit": case "withdraw":
                    UI("Open");UI("SelectPill");UI("SetQuantity",qty);UI(action=="deposit"?"Deposit":"Withdraw");break;
                }
                due=Environment.TickCount64+650;
                return;
            }
            if(Environment.TickCount64<due)return;
            int pills=PlayerTeamManager.Instance.TeamInventory.GetItemCountById(23204);
            string shot=Path.Combine(root,nonce+".png");
            ScreenCapture.CaptureScreenshot(shot,1);
            using var view=JsonDocument.Parse((string)panel.GetMethod("ReadView",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public).Invoke(null,null));
            var state=new {Action=action,PID=Environment.ProcessId,Role=role,Campaign=campaign,Candidate=pin,Nonce=nonce,Requested=qty,Map=1301,NativePills=pills,Panel=view.RootElement.Clone(),Frame=Time.frameCount,Screenshot=shot};
            string dest=Path.Combine(root,nonce+".json");
            File.WriteAllText(dest+".tmp",JsonSerializer.Serialize(state));File.Move(dest+".tmp",dest);
            logger.LogInfo($"STASH98 QA READBACK role={role} pid={Environment.ProcessId} action={action} nonce={nonce} map=1301 pills={pills}");
            action=null;
        }catch(Exception e){
            logger.LogWarning("STASH98 QA refused "+e.GetBaseException().Message);
            if(action!=null){File.WriteAllText(Path.Combine(root,nonce+".error"),e.GetBaseException().Message);action=null;}
            if(File.Exists(inbox))File.Move(inbox,inbox+"."+Guid.NewGuid().ToString("N")+".rejected");
        }
    }
}
