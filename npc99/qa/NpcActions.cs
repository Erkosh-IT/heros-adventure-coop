using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.QA;

// A local evidence adapter for the isolated two-game lab.
[BepInPlugin("local.herosadventure.qa.npc99","NPC dialogue QA observer","0.9.9")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class NpcActions : BasePlugin
{
    private static string role, root, pin, campaign, inbox;
    private static System.Reflection.MethodInfo panelRead;
    private static ManualLogSource logger;
    private static long next;
    private static string loadNonce;
    private static bool initiated;
    private static int loadMap;
    private static long loadExpiry;
    public override void Load()
    {
        role=Environment.UserName switch {"HeroHost"=>"Host","HeroJoin"=>"Join",_=>null};
        if(role==null || Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE")=="1" ||
            Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT")!=@"C:\Users\Hero"+role ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0)) return;
        using var self=Process.GetCurrentProcess();
        if(!string.Equals(self.MainModule.FileName,@"C:\HeroDual\"+role+@"\Wulin.exe",StringComparison.OrdinalIgnoreCase))return;
        using var lab=JsonDocument.Parse(File.ReadAllText(@"C:\HeroSmoke\npc99.json"));
        var coop=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics");
        panelRead=coop.GetType("HerosAdventureCoop.StashPanel",true).GetMethod("ReadView",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public);
        pin=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(coop.Location)));
        var observer=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(NpcActions).Assembly.Location)));
        if(pin!=lab.RootElement.GetProperty("Candidate").GetString() || observer!=lab.RootElement.GetProperty("Observer").GetString())return;
        var cfg=File.ReadAllLines(Path.Combine(Paths.ConfigPath,"local.herosadventure.coop.diagnostics.cfg"));
        string Value(string key)=>cfg.Single(l=>l.StartsWith(key+" = ",StringComparison.Ordinal)).Substring(key.Length+3).Trim();
        if(Value("IPv4")!="127.0.0.1" || Value("Mode")!=role)return;
        campaign=Guid.Parse(Value("CampaignId")).ToString("N");
        root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA99");
        if(root!=@"C:\Users\Hero"+role+@"\AppData\Local\HeroCoopQA99")return;
        Directory.CreateDirectory(root);
        if(File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))return;
        inbox=Path.Combine(root,$"observe-{self.Id}.request");
        var h=new Harmony("local.herosadventure.qa.npc99.observe");
        logger=Log;
        NpcProbe.Install(h,logger);
        NpcFixture.Install(h,logger);
        h.Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),postfix:new HarmonyMethod(typeof(NpcActions),nameof(Tick)));
        logger.LogInfo($"NPC99 QA READY role={role} pid={self.Id} pin={pin}");
    }

    private static void Tick()
    {
        if(Environment.TickCount64<next)return;
        next=Environment.TickCount64+150;
        if(loadNonce!=null){
            try{
                if(DateTime.UtcNow.Ticks>loadExpiry) throw new TimeoutException("Native house save did not finish loading");
                if(!initiated) initiated=NpcSaveProbe.Load(loadMap);
                if(!initiated || GameManager.IsLoadingMap || !MapManager.HasInstance ||
                    MapManager.Instance.GetCurMapID()!=loadMap || !RoamingManager.PlayerIsControlable)return;
                Capture(loadNonce);loadNonce=null;return;
            }catch(Exception e){File.WriteAllText(Path.Combine(root,loadNonce+".error"),e.GetBaseException().Message);loadNonce=null;return;}
        }
        if(!File.Exists(inbox))return;
        var info=new FileInfo(inbox);
        if(info.Length>256 || info.Attributes.HasFlag(FileAttributes.ReparsePoint))return;
        string nonce=null;
        try{
            string[] request=File.ReadAllText(inbox).Trim().Split('/');
            if(request.Length!=5 || !ValidAction(request[4]) || request[0]!=pin || request[1]!=Environment.ProcessId.ToString() ||
                !long.TryParse(request[2],out long expiry) || expiry<DateTime.UtcNow.Ticks || expiry>DateTime.UtcNow.AddMinutes(4).Ticks ||
                !Guid.TryParseExact(request[3],"N",out var id) || id==Guid.Empty)throw new IOException("Unbound observation request");
            nonce=id.ToString("N");
            File.Move(inbox,Path.Combine(root,nonce+".claimed"));
            string op=request[4];
            if(op=="loadhouse" || op.StartsWith("load_",StringComparison.Ordinal)){
                loadMap=op=="loadhouse"?1107:int.Parse(op.Substring(5));
                string marker=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA98","qa-load-"+Environment.ProcessId+".request");
                if(!File.Exists(marker))File.WriteAllText(marker,"1301"); // Arm only the existing localized title prompt helper.
                loadNonce=nonce;loadExpiry=expiry;initiated=false;return;
            }
            if(op=="fixture")NpcFixture.Enter(1107);
            if(op.StartsWith("enter_",StringComparison.Ordinal))NpcFixture.Enter(int.Parse(op.Substring(6)));
            if(op.StartsWith("talk_",StringComparison.Ordinal))NpcProbe.Talk(int.Parse(op.Substring(5)));
            if(op=="savehouse")NpcSaveProbe.Save();
            if(op.StartsWith("save_",StringComparison.Ordinal))NpcSaveProbe.Save(int.Parse(op.Substring(5)));
            Capture(nonce);
        }catch(Exception e){
            logger.LogWarning("NPC99 capture failed "+e);
            if(nonce!=null)File.WriteAllText(Path.Combine(root,nonce+".error"),e.GetBaseException().Message);
            if(File.Exists(inbox))File.Move(inbox,inbox+"."+Guid.NewGuid().ToString("N")+".rejected");
        }
    }
    private static bool ValidAction(string op){
        if(op is "observe" or "fixture" or "savehouse" or "loadhouse") return true;
        var fields=op.Split('_');
        if(fields.Length!=2 || !int.TryParse(fields[1],out int n))return false;
        return fields[0]=="talk"?n>0 && n<1000000:(fields[0] is "enter" or "save" or "load") && (n is 1101 or 1103 or 1104 or 1105 or 1106 or 1107 or 1108 or 20310);
    }
    private static void Capture(string nonce){
            using var payload=JsonDocument.Parse(NpcProbe.Observe());
            using var ui=JsonDocument.Parse((string)panelRead.Invoke(null,null));
            string story;try{story=NpcSaveProbe.Read();}catch(Exception e){story=JsonSerializer.Serialize(new {Error=e.GetBaseException().Message});}
            using var progression=JsonDocument.Parse(story);
            var state=new {Personal=progression.RootElement.Clone(),Panel=ui.RootElement.Clone(),Candidate=pin, Role=role, PID=Environment.ProcessId, Campaign=campaign, Nonce=nonce,Frame=Time.frameCount,
                Utc=DateTime.UtcNow,Native=payload.RootElement.Clone()};
            string prefix=Path.Combine(root,nonce);
            ScreenCapture.CaptureScreenshot(prefix+".png",1);
            File.WriteAllText(prefix+".tmp",JsonSerializer.Serialize(state));
            File.Move(prefix+".tmp",prefix+".json");
            logger.LogInfo($"NPC99 OBSERVED role={role} frame={Time.frameCount} nonce={nonce}");
    }
}
