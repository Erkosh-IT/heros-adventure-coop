using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net.NetworkInformation;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using WuLin;

namespace HerosAdventureCoop.QA;
[BepInPlugin("local.herosadventure.qa.withdraw-eligibility","Offline read-only withdrawal eligibility observer","0.9.6")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class Eligibility : BasePlugin
{
    private static ManualLogSource log;
    private static Type native;
    private static long next;
    private static int attempts;
    private const BindingFlags Fields=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    public override void Load()
    {
        using var process=Process.GetCurrentProcess();
        if(Environment.UserName!="HeroJoin" || Paths.BepInExRootPath!=@"C:\HeroDual\Join\BepInEx" ||
           Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT")!=@"C:\Users\HeroJoin" ||
           !string.Equals(process.MainModule.FileName,@"C:\HeroDual\Join\Wulin.exe",StringComparison.OrdinalIgnoreCase) ||
           NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up &&
             n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count>0)) return;
        var asm=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics");
        native=asm.GetType("HerosAdventureCoop.NativeDeposit",true);
        log=Log;
        new Harmony("local.herosadventure.qa.withdraw-eligibility").Patch(AccessTools.DeclaredMethod(typeof(GameManager),"Update", Type.EmptyTypes),postfix:new HarmonyMethod(typeof(Eligibility),nameof(Observe)));
    }
    private static void Observe()
    {
        if(Environment.TickCount64<next || attempts>=6 || native.GetField("withdrawalBag",Fields).GetValue(null)==null)return;
        next=Environment.TickCount64+3500;
        attempts++;
        try
        {
            var pack=PlayerTeamManager.Instance.TeamInventory;
            var obj=BaseDataClass.GetGameData<GameData.ItemDataScriptObject>();
            var data=obj?.GetData(23204);
            var observed=native.GetMethod("ObserveBag",Fields);
            string Bag(bool w){var b=observed.Invoke(null,new object[]{w});return (string)b.GetType().GetProperty("Hash").GetValue(b);}
            object Field(string name)=>native.GetField(name,Fields).GetValue(null);
            string Dir=(string)Field("directory");
            var slot=native.Assembly.GetType("HerosAdventureCoop.SlotContent");
            var disk=slot.GetMethod("Read",Fields).Invoke(null,new object[]{Dir});
            var digest=slot.GetProperty("Digest");
            log.LogInfo($"ELIGIBILITY attempt={attempts} control={RoamingManager.PlayerIsControlable} count={pack.GetItemCountById(23204)} capacity={pack.Capacity} slots={pack.Contents.Count} catalog={obj!=null} data={data!=null} stackable={data?.IsStackable} space={(data!=null && pack.HasSpace(data,1))} bag={Bag(false)} expectedBag={Field("originalBag")} withdraw={Bag(true)} expectedWithdraw={Field("withdrawalBag")} disk={digest.GetValue(disk)} loaded={digest.GetValue(Field("loaded"))}");
        }
        catch(Exception e){log.LogWarning("ELIGIBILITY error="+e);}
    }
}
