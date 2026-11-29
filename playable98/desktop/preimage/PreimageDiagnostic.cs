using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using WuLin;

namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.stash98.preimage","Stash preimage comparison","0.9.8")]
[BepInDependency("local.herosadventure.qa.stash98")]
public sealed class PreimageDiagnostic : BasePlugin
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private static Type bag;
    private static MethodInfo view, readSlot;
    private static ManualLogSource logger;
    private static long next;
    private static bool reported;

    public override void Load()
    {
        if (Environment.GetEnvironmentVariable("HERO_COOP_DESKTOP_SCOPE") != "1") return;
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var actions = assemblies.Single(a => a.GetName().Name == "HerosAdventureCoop.QA.StashActions");
        // The existing adapter sets logger only after its exact profile, executable,
        // loopback configuration and both installed DLL pins pass its checks.
        if (actions.GetType("HerosAdventureCoop.QA.StashActions",true)
            .GetField("logger",Static).GetValue(null) == null) return;
        var candidate = assemblies.Single(a => a.GetName().Name == "HerosAdventureCoop.Diagnostics");
        bag = candidate.GetType("HerosAdventureCoop.NativeStashBag",true);
        view = candidate.GetType("HerosAdventureCoop.StashPanel",true).GetMethod("ReadView",Static);
        readSlot = candidate.GetType("HerosAdventureCoop.SlotContent",true).GetMethod("Read",Static);
        logger = Log;
        new Harmony("local.herosadventure.qa.stash98.preimage").Patch(
            AccessTools.DeclaredMethod(typeof(GameManager),"Update",Type.EmptyTypes),
            postfix:new HarmonyMethod(typeof(PreimageDiagnostic),nameof(Tick)));
    }

    private static object Field(string name) => bag.GetField(name,Static).GetValue(null);
    private static string Member(object record,string field) => (string)record.GetType().GetProperty(field).GetValue(record);

    private static void Tick()
    {
        if (Environment.TickCount64 < next) return;
        next = Environment.TickCount64 + 1000;
        try
        {
            if (!RoamingManager.IsRoamingMode || GameManager.IsLoadingMap || !SaveManager.HasInstance ||
                SaveManager.Instance.IsSavingOrLoading || !PlayerTeamManager.HasInstance) return;
            using var panel = JsonDocument.Parse((string)view.Invoke(null,null));
            if (panel.RootElement.GetProperty("Transfer").GetString() != "Inventory or checkpoint changed; save and reload")
            { reported = false; return; }
            if (reported) return;
            reported = true;
            var team = PlayerTeamManager.Instance;
            bool packSame = team.TeamInventory?.Pointer == (IntPtr)Field("decodedPack");
            bool partySame = team.dataContainer?.initedObject?.Pointer == (IntPtr)Field("decodedParty");
            string expectedSlot = Member(Field("loaded"),"Digest");
            string liveSlot = Member(readSlot.Invoke(null,new[]{Field("directory")}),"Digest");
            string expectedBag = (string)Field("originalBag");
            string liveBag = Member(bag.GetMethod("ObserveBag",Static).Invoke(null,new object[]{0}),"Hash");
            logger.LogInfo($"STASH98 PREIMAGE-DETAIL packSame={packSame} partySame={partySame} slotSame={expectedSlot==liveSlot} bagSame={expectedBag==liveBag} expectedBag={expectedBag} observedBag={liveBag}");
        }
        catch (Exception ex)
        {
            next = long.MaxValue;
            logger.LogWarning("STASH98 PREIMAGE-DETAIL unavailable: " + ex.GetBaseException().Message);
        }
    }
}
