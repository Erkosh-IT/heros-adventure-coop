using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using WuLin;

namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.withdrawal-cases","Offline Sandbox withdrawal cut observer","0.9.6")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class WithdrawalCases : BasePlugin
{
    private static string role, pin, campaign, stem;
    private static long started;
    public override void Load()
    {
        using var self = Process.GetCurrentProcess();
        role = Environment.UserName switch { "HeroHost" => "Host", "HeroJoin" => "Join", _ => null };
        string game = @"C:\HeroDual\"+role;
        if (role == null || !string.Equals(self.MainModule.FileName,Path.Combine(game,"Wulin.exe"),StringComparison.OrdinalIgnoreCase) ||
            Paths.BepInExRootPath != Path.Combine(game,"BepInEx") ||
            Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT") != @"C:\Users\Hero"+role ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count!=0)) return;
        string marker=@"C:\HeroSmoke\withdrawal-case-candidate.txt";
        if(!File.Exists(marker))return;
        pin=File.ReadAllText(marker).Trim();
        if(pin!=Digest(Path.Combine(Paths.BepInExRootPath,"plugins","HerosAdventureCoop.Diagnostics.dll")))return;
        campaign=Guid.Parse(File.ReadAllText(@"C:\HeroSmoke\campaign.txt").Trim()).ToString("N");
        started=self.StartTime.ToUniversalTime().Ticks;
        stem=Path.Combine(Paths.BepInExRootPath,$"qa-cut96-{self.Id}-{started}");
        var assembly=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics");
        var type=assembly.GetType("HerosAdventureCoop.WithdrawalRuntime",true);
        var ev=type.GetEvent("ObservedBoundary",BindingFlags.NonPublic|BindingFlags.Static);
        ev.GetAddMethod(true).Invoke(null,new object[]{(Action<string,Guid>)Observe});
        Log.LogInfo($"WITHDRAW QA CUT READY role={role} pid={self.Id} pin={pin}");
    }

    private static string Digest(string path)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var sha=SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(file));
    }
    private static void Write(string path,object value)
    {
        using(var f=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
        {JsonSerializer.Serialize(f,value);f.Flush(true);}
        File.Move(path+".tmp",path);
    }
    private static void Observe(string point,Guid receipt)
    {
        string arm=stem+".arm";
        if(!File.Exists(arm))return;
        using var request=JsonDocument.Parse(File.ReadAllText(arm));
        var m=request.RootElement;
        string wanted=m.GetProperty("Point").GetString();
        bool mid=wanted=="mid-save" && point=="added-before-save";
        if(wanted!=point && !mid)return;
        if(m.GetProperty("Campaign").GetString()!=campaign || m.GetProperty("Candidate").GetString()!=pin ||
            m.GetProperty("PID").GetInt32()!=Environment.ProcessId || m.GetProperty("StartedTicks").GetInt64()!=started ||
            m.GetProperty("Role").GetString()!=role ||
            m.GetProperty("ExpiresUTC").GetDateTime().ToUniversalTime()<DateTime.UtcNow || receipt==Guid.Empty) return;
        bool eligible=role=="Host" ? point is "before-reserve" or "reserved-before-permit" or "finalized-before-ack"
            : point is "added-before-save" or "saved-before-proof";
        if(!eligible)return;
        int pills=PlayerTeamManager.Instance.TeamInventory.GetItemCountById(23204);
        if(pills!=1)return;
        File.Move(arm,stem+".claimed");
        Write(stem+".witness",new {Campaign=campaign,Candidate=pin,PID=Environment.ProcessId,StartedTicks=started,Role=role,
            Requested=wanted,Point=point,Receipt=receipt,Pills=pills,Utc=DateTime.UtcNow});
        if(!mid){Process.GetCurrentProcess().Kill();return;}
        string slot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            @"AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0");
        string[] files=Directory.GetFiles(slot,"*.save").Where(p=>Path.GetFileName(p)!="SaveObjectRandomBattle.save").ToArray();
        if(files.Length!=15)throw new IOException("Expected fifteen active save members");
        var original=files.Select(p=>(Path:p,Hash:Digest(p),Stamp:File.GetLastWriteTimeUtc(p))).ToArray();
        // The worker touches regular files only. Unity and native inventory access stay on the main thread.
        var t=new Thread(()=>{
            var timer=Stopwatch.StartNew();
            while(timer.Elapsed.TotalSeconds<45)
            {
                foreach(var item in original)
                {
                    try{
                        if(File.GetLastWriteTimeUtc(item.Path)==item.Stamp || Digest(item.Path)==item.Hash)continue;
                        bool mixed=Enumerable.Reverse(original).Any(other=>other.Path!=item.Path && Digest(other.Path)==other.Hash);
                        if(!mixed)return;
                        Process.GetCurrentProcess().Kill();
                        return;
                    }catch(IOException){}
                }
                Thread.Sleep(1);
            }
        }){IsBackground=true,Name="Offline native save interruption"};
        t.Start();
    }
}
