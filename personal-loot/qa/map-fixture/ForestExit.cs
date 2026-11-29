using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using WuLin;

[assembly: AssemblyVersion("0.9.3.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.personalmap", "Personal loot scene QA", "0.9.3")]
public sealed class ForestExit : BasePlugin
{
    private const int Forest = 1400;
    private const int Village = 1100;
    private static ForestExit instance;
    private static Harmony hooks;
    private static bool usedEntry, sawSceneLoad, entered, stopped, stepping;
    private static string request;
    public override void Load()
    {
        var user = Environment.UserName;
        if (user != "HeroHost") return;
        string expected = @"C:\HeroDual\" + user.Substring(4) + @"\BepInEx";
        if (!string.Equals(Path.GetFullPath(Paths.BepInExRootPath), expected, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(@"C:\HeroSmoke\personal-map-sha256.txt") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0))
            return;
        var tick = AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes);
        var load = AccessTools.DeclaredMethod(typeof(GameManager), "LoadMap", new[] {typeof(int), typeof(bool), typeof(bool)});
        if (tick == null || load == null) throw new MissingMethodException("QA native scene methods");
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        if (!string.Equals(process.MainModule.FileName, @"C:\HeroDual\Host\Wulin.exe", StringComparison.OrdinalIgnoreCase)) return;
        request = Path.Combine(Paths.BepInExRootPath, "qa-personal-map-" + process.Id + ".request");
        instance = this;
        hooks = new Harmony("local.herosadventure.qa.personalmap");
        hooks.Patch(load, prefix: new HarmonyMethod(typeof(ForestExit), nameof(SceneLoad)));
        hooks.Patch(tick, postfix: new HarmonyMethod(typeof(ForestExit), nameof(Update)));
        Log.LogInfo("FIXTURE READY role=" + user + " waiting for PID-scoped forest exit request");
    }

    private static void SceneLoad(int __0, bool __1, ref bool __2)
    {
        if (!stepping) return;
        if (__0 != Village || __1)
        {
            Stop("unexpected transition during armed entry, map=" + __0);
            return;
        }
        // Stock StartTeleport always passes true here. The existing third option gates first-exploration XP.
        __2 = false;
        if (sawSceneLoad) { Stop("unexpected repeated native fixture load"); return; }
        sawSceneLoad = true;
        instance.Log.LogInfo("FIXTURE SCENE source=1400 destination=1100 battle=false checkExploreExp=false singleUse=true");
        if (!RoamingManager.IsTeleporting || !MapManager.HasInstance ||
            MapManager.Instance.GetCurMapID() != Forest)
            Stop("unexpected source of the fixture target; exploration suppressed and walking disabled");
    }

    private static IEnumerator RunNativeEntry(Il2CppSystem.Collections.IEnumerator native)
    {
        while (true)
        {
            bool next;
            stepping = true;
            try { next = native.MoveNext(); }
            finally { stepping = false; }
            if (!next) break;
            // Unity schedules the native wait object. No coroutine work is accelerated or skipped.
            yield return native.Current;
        }
        if (!sawSceneLoad) Stop("native fixture iterator finished without the expected LoadMap");
    }

    private static void Stop(string why)
    {
        stopped = true;
        instance.Log.LogWarning("FIXTURE STOP " + why);
    }

    private static void Update(RoamingManager __instance)
    {
        if (stopped) return;
        try
        {
            if (!MapManager.HasInstance) return;
            var map = MapManager.Instance;
            int id = map.GetCurMapID();
            if (usedEntry && id == Village && (RoamingManager.IsInStory || RoamingManager.PrepareToBattle))
            {
                Stop("native story or battle reached on map=" + id);
                return;
            }
            bool entryKey = !usedEntry && File.Exists(request);
            var player = __instance.player;
            if (GameManager.IsLoadingMap || RoamingManager.IsTeleporting || !RoamingManager.IsRoamingMode ||
                !RoamingManager.PlayerIsControlable || RoamingManager.IsInStory || RoamingManager.PrepareToBattle ||
                Time.timeScale <= 0 || !player || !player.gameObject.activeInHierarchy || RoamingManager.CurMapId != id)
            {
                
                return;
            }
            if (entryKey && id == Forest && !usedEntry)
            {
                if (File.ReadAllText(request).Trim() != "1400 1100") { Stop("unexpected request"); return; }
                File.Move(request, request + ".consumed");
                usedEntry = true;
                instance.Log.LogInfo($"FIXTURE ENTRY requested from={id} grid={player.Pos} destination=1100 arrival=(4,16,0)");
                // The actual western world-map gateway's destination, x and y. No optional facing or trigger.
                var native = __instance.StartTeleportInternal(new[]{Village,4,16}, false);
                if (native == null) { Stop("missing native scene coroutine"); return; }
                BepInEx.Unity.IL2CPP.Utils.MonoBehaviourExtensions.StartCoroutine(__instance, RunNativeEntry(native));
                return;
            }
            if (id != Village || !sawSceneLoad) return;
            if (!entered)
            {
                entered = true;
                instance.Log.LogInfo($"FIXTURE ROAMING map={id} grid={player.Pos} scene={player.gameObject.scene.handle}");
            }
        }
        catch (Exception ex) { Stop("exception " + ex); }
    }

    public override bool Unload()
    {
        hooks?.UnpatchSelf();
        return true;
    }
}
