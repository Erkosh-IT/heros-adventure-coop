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
using HarmonyLib;
using WuLin;

namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.deposit-cut","Sandbox deposit interruption observer","0.9.5")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class DepositCut : BasePlugin
{
    private static readonly string root = @"C:\HeroDual\Host\BepInEx";
    private static MethodInfo receiptGetter;
    private static FieldInfo ledgerField;
    private static string arm, candidate;
    private static Guid campaign;
    public override void Load()
    {
        using var game = Process.GetCurrentProcess();
        if (Environment.UserName != "HeroHost" || Paths.BepInExRootPath != root ||
            !string.Equals(game.MainModule.FileName, @"C:\HeroDual\Host\Wulin.exe", StringComparison.OrdinalIgnoreCase) ||
            Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT") != @"C:\Users\HeroHost" ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0))
            return;
        using var lab = JsonDocument.Parse(File.ReadAllText(@"C:\HeroSmoke\recovery-lab.json"));
        if (lab.RootElement.GetProperty("Scope").GetString() != "TheLastGame GSE 0.9.5 disposable host deposit") return;
        candidate = lab.RootElement.GetProperty("Candidate").GetString();
        using var stream = File.OpenRead(Path.Combine(root, "plugins", "HerosAdventureCoop.Diagnostics.dll"));
        if (Convert.ToHexString(SHA256.Create().ComputeHash(stream)) != candidate) return;
        campaign = Guid.Parse(File.ReadAllText(@"C:\HeroDual\deposit-test-campaign.txt").Trim());
        var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "HerosAdventureCoop.Diagnostics");
        ledgerField = AccessTools.Field(assembly.GetType("HerosAdventureCoop.StashRuntime", true), "ledger");
        receiptGetter = AccessTools.PropertyGetter(ledgerField.FieldType, "Receipt");
        arm = Path.Combine(root, "qa-deposit-cut-" + game.Id);
        new Harmony("local.herosadventure.qa.deposit-cut").Patch(
            AccessTools.DeclaredMethod(typeof(SaveManager),"SaveManual",new[]{typeof(int),typeof(string),typeof(bool)}),
            prefix: new HarmonyMethod(typeof(DepositCut), nameof(BeforeManual)));
        Log.LogInfo($"DEPOSIT CUT READY pid={game.Id} candidate={candidate}");
    }

    // The controller may stop only this game after reading the durable witness. A
    // stale marker cannot arm another PID, campaign or transaction.
    private static bool BeforeManual(int __0, bool __2)
    {
        if (__0 != 0 || !__2 || !File.Exists(arm + ".arm")) return true;
        bool claimed = false;
        try
        {
            using var request = JsonDocument.Parse(File.ReadAllText(arm + ".arm"));
            var m = request.RootElement;
            if (m.GetProperty("PID").GetInt32() != Environment.ProcessId ||
                m.GetProperty("Campaign").GetGuid() != campaign || m.GetProperty("Candidate").GetString() != candidate ||
                DateTime.UtcNow > m.GetProperty("Expires").GetDateTime().ToUniversalTime()) return true;
            var receipt = receiptGetter.Invoke(ledgerField.GetValue(null), null);
            if (receipt == null) return true;
            object Prop(string name) => AccessTools.Property(receipt.GetType(), name).GetValue(receipt);
            if (Prop("Phase").ToString() != "Removed") return true;
            int pills = PlayerTeamManager.Instance.TeamInventory.GetItemCountById(23204);
            if (pills != 1) return true;
            File.Move(arm + ".arm", arm + ".claimed");
            claimed = true;
            var witness = new { PID = Environment.ProcessId, Campaign = campaign, Candidate = candidate,
                Cut = "BeforeNativeManualSave", Phase = "Removed", Pills = pills, Transaction = (Guid)Prop("Id"),
                Origin = (Guid)Prop("OriginProcess"), BeforeSlot = (string)Prop("BeforeSlot"), AfterBag = (string)Prop("AfterBag") };
            using (var file = new FileStream(arm + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(file, witness);
                file.Flush(true);
            }
            File.Move(arm + ".tmp", arm + ".witness");
            Thread.Sleep(20000);
            return false;
        }
        catch { return !claimed; }
    }
}
