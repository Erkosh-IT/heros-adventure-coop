using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using WuLin;

namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.deposit-input","Sandbox Host deposit input","0.9.6")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class TransferInput : BasePlugin
{
    private static readonly string Role = Environment.UserName == "HeroJoin" ? "Join" : "Host";
    private static readonly string Root = $@"C:\HeroDual\{Role}\BepInEx";
    private static ManualLogSource logger;
    private static MethodInfo request;
    private static string path, campaign, candidate;
    private static byte[] secret;
    private static long next;

    public override void Load()
    {
        using var proc = Process.GetCurrentProcess();
        if (Environment.UserName != "Hero" + Role || Paths.BepInExRootPath != Root ||
            Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT") != $@"C:\Users\Hero{Role}" ||
            !string.Equals(proc.MainModule.FileName, $@"C:\HeroDual\{Role}\Wulin.exe", StringComparison.OrdinalIgnoreCase) ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0)) return;
        using var lab = JsonDocument.Parse(File.ReadAllText(@"C:\HeroSmoke\recovery-lab.json"));
        if (lab.RootElement.GetProperty("Scope").GetString() != "TheLastGame GSE 0.9.6 disposable withdrawal") return;
        var loaded = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "HerosAdventureCoop.Diagnostics");
        var local = Path.Combine(Root, "plugins", "HerosAdventureCoop.Diagnostics.dll");
        byte[] image = File.ReadAllBytes(local);
        candidate = Convert.ToHexString(SHA256.HashData(image));
        if (candidate != lab.RootElement.GetProperty("Candidate").GetString()) return;
        using var pe = new PEReader(new MemoryStream(image, false));
        var metadata = pe.GetMetadataReader();
        if (loaded.GetName().Version != new Version(0,9,6,0) ||
            loaded.ManifestModule.ModuleVersionId != metadata.GetGuid(metadata.GetModuleDefinition().Mvid)) return;
        string[] lines = File.ReadAllLines(Path.Combine(Root,"config","local.herosadventure.coop.diagnostics.cfg"));
        string Read(string name) => lines.Single(s => s.StartsWith(name + " = ",StringComparison.Ordinal)).Substring(name.Length + 3).Trim();
        campaign = Guid.Parse(Read("CampaignId")).ToString("N");
        secret = Convert.FromHexString(Read("SessionToken"));
        if (secret.Length != 16 || Read("Mode") != Role || Read("IPv4") != "127.0.0.1") return;
        request = AccessTools.DeclaredMethod(loaded.GetType("HerosAdventureCoop.StashRuntime", true), Role == "Host" ? "RequestHostDeposit" : "RequestJoinWithdrawal", Type.EmptyTypes);
        if (request == null || !request.IsStatic || request.ReturnType != typeof(void)) return;
        logger = Log;
        path = Path.Combine(Root, "qa-deposit-input-" + proc.Id);
        new Harmony("local.herosadventure.qa.deposit-input").Patch(
            AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(TransferInput),nameof(Dispatch)));
        Log.LogInfo($"DEPOSIT INPUT READY pid={proc.Id} campaign={campaign} candidate={candidate}");
    }

    private static void Dispatch()
    {
        if (Environment.TickCount64 < next) return;
        next = Environment.TickCount64 + 200;
        if (!File.Exists(path)) return;
        try
        {
            var file = new FileInfo(path);
            if (file.Length > 384 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException();
            string[] lines = File.ReadAllLines(path);
            string[] parts = lines[0].Split('/');
            if (lines.Length != 2 || parts.Length != 6 || parts[0] != "transfer-" + Role ||
                parts[1] != campaign || parts[2] != candidate || parts[3] != Environment.ProcessId.ToString() ||
                !Guid.TryParseExact(parts[4],"N",out Guid nonce) || nonce == Guid.Empty ||
                !long.TryParse(parts[5],out long expiry) || expiry < DateTime.UtcNow.Ticks ||
                expiry > DateTime.UtcNow.AddMinutes(1).Ticks ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(lines[1]),HMACSHA256.HashData(secret,Encoding.ASCII.GetBytes(lines[0]))))
                throw new InvalidDataException();
            if (!RoamingManager.IsRoamingMode || !RoamingManager.PlayerIsControlable || RoamingManager.IsInStory ||
                RoamingManager.PrepareToBattle || GameManager.IsLoadingMap || !SaveManager.HasInstance ||
                SaveManager.Instance.IsSavingOrLoading) return;
            string receipt = path + "." + nonce.ToString("N") + ".claimed";
            File.Move(path, receipt);
            logger.LogInfo($"DEPOSIT INPUT dispatch pid={Environment.ProcessId} nonce={nonce:N} campaign={campaign}");
            request.Invoke(null,null);
        }
        catch (Exception e)
        {
            if (File.Exists(path)) File.Move(path,path + "." + Guid.NewGuid().ToString("N") + ".rejected");
            logger.LogWarning("DEPOSIT INPUT refused " + e.GetType().Name);
        }
    }
}
