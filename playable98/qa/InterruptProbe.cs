using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using WuLin;

namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.stash98cut","Offline stash interruption observer","0.9.8")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class InterruptProbe : BasePlugin
{
    private static string arm, candidate;
    public override void Load()
    {
        if(Environment.UserName!="HeroJoin" || Paths.BepInExRootPath!=@"C:\HeroDual\Join\BepInEx" ||
            Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT")!=@"C:\Users\HeroJoin" ||
            Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE")=="1" ||
            !File.Exists(@"C:\HeroSmoke\qa98.json") || NetworkInterface.GetAllNetworkInterfaces().Any(n=>
                n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback &&
                n.GetIPProperties().UnicastAddresses.Count>0))return;
        using var self=Process.GetCurrentProcess();
        if(!string.Equals(self.MainModule.FileName,@"C:\HeroDual\Join\Wulin.exe",StringComparison.OrdinalIgnoreCase))return;
        var a=AppDomain.CurrentDomain.GetAssemblies().Single(x=>x.GetName().Name=="HerosAdventureCoop.Diagnostics");
        candidate=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location)));
        using var info=JsonDocument.Parse(File.ReadAllText(@"C:\HeroSmoke\qa98.json"));
        if(info.RootElement.GetProperty("Candidate").GetString()!=candidate)return;
        arm=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA98","cut98-"+self.Id+".json");
        var hook=AccessTools.DeclaredMethod(a.GetType("HerosAdventureCoop.Stash.RepeatStash",true),"DurableApplied",new[]{typeof(Guid)});
        if(hook==null || !hook.IsStatic)return;
        new Harmony("local.herosadventure.qa.stash98cut").Patch(hook,postfix:new HarmonyMethod(typeof(InterruptProbe),nameof(After)));
        Log.LogInfo($"STASH98 QA CUT READY pid={self.Id} candidate={candidate}");
    }
    private static void After(Guid __0)
    {
        if(!File.Exists(arm))return;
        using var j=JsonDocument.Parse(File.ReadAllText(arm));
        var v=j.RootElement;
        if(v.GetProperty("Candidate").GetString()!=candidate || v.GetProperty("PID").GetInt32()!=Environment.ProcessId ||
            v.GetProperty("Expires").GetInt64()<DateTime.UtcNow.Ticks || __0==Guid.Empty)return;
        var nonce=Guid.ParseExact(v.GetProperty("Nonce").GetString(),"N").ToString("N");
        var pack=PlayerTeamManager.Instance.TeamInventory;
        int count=pack.GetItemCountById(23204);
        if(count!=1 || MapManager.Instance.GetCurMapID()!=1301)return;
        string dest=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA98",nonce+".cut");
        using(var fs=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
        {
            byte[] data=JsonSerializer.SerializeToUtf8Bytes(new {Boundary="DurableApplied",Receipt=__0,PID=Environment.ProcessId,NativePills=count,Candidate=candidate,Nonce=nonce});
            fs.Write(data);fs.Flush(true);
        }
        Process.GetCurrentProcess().Kill();
    }
}
