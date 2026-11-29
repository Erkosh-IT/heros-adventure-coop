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

[assembly: AssemblyVersion("0.9.0.0")]
namespace HerosAdventureCoop.QA;

[BepInPlugin("local.herosadventure.qa.forgetravel", "Forge QA Scene Fixture", "0.9.0")]
public sealed class ForgeTravel : BasePlugin
{
    private const int Forest = 1400;
    private const int Village = 1100;
    private static ForgeTravel instance;
    private static Harmony hooks;
    private static bool usedEntry, sawSceneLoad, entered, stopped, stepping;
    private static Vector3Int? walkTarget;
    private static int nextCandidate;
    private static readonly Vector3Int[] StandingCells = {
        new(22,25,0), new(21,25,0), new(22,24,0), new(24,25,0),
        new(23,26,0), new(24,24,0), new(22,26,0), new(23,27,0)
    };

    public override void Load()
    {
        var user = Environment.UserName;
        if (user != "HeroHost" && user != "HeroJoin") return;
        string expected = @"C:\HeroDual\" + user.Substring(4) + @"\BepInEx";
        if (!string.Equals(Path.GetFullPath(Paths.BepInExRootPath), expected, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(@"C:\HeroSmoke\fixture-sha256.txt") ||
            NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Count > 0))
            return;
        var tick = AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes);
        var load = AccessTools.DeclaredMethod(typeof(GameManager), "LoadMap", new[] {typeof(int), typeof(bool), typeof(bool)});
        if (tick == null || load == null) throw new MissingMethodException("QA native scene methods");
        instance = this;
        hooks = new Harmony("local.herosadventure.qa.forgetravel");
        hooks.Patch(load, prefix: new HarmonyMethod(typeof(ForgeTravel), nameof(SceneLoad)));
        hooks.Patch(tick, postfix: new HarmonyMethod(typeof(ForgeTravel), nameof(Update)));
        Log.LogInfo("FIXTURE READY role=" + user + " F6=enter village from forest once F7=walk toward forge");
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
                Stop("native story or battle reached; no interaction or further path request");
                return;
            }
            bool entryKey = Input.GetKeyDown(KeyCode.F6), walkKey = Input.GetKeyDown(KeyCode.F7);
            var player = __instance.player;
            if (GameManager.IsLoadingMap || RoamingManager.IsTeleporting || !RoamingManager.IsRoamingMode ||
                !RoamingManager.PlayerIsControlable || RoamingManager.IsInStory || RoamingManager.PrepareToBattle ||
                Time.timeScale <= 0 || !player || !player.gameObject.activeInHierarchy || RoamingManager.CurMapId != id)
            {
                if (entryKey || walkKey) instance.Log.LogInfo("FIXTURE refused: no stable controllable roaming actor");
                return;
            }
            if (entryKey && id == Forest && !usedEntry)
            {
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
            if (walkTarget.HasValue && player.Pos == walkTarget.Value)
            {
                instance.Log.LogInfo($"FIXTURE ARRIVED map={id} grid={player.Pos}");
                walkTarget = null;
            }
            if (!walkKey) return;
            if (!map.mMapEntityList.TryGetValue(Village, out var entity) || entity == null || entity.mMapID != Village)
            { Stop("village entity unavailable"); return; }
            var tr = entity.GetBuildingTransformBySaveID(116);
            var b = tr ? tr.GetComponent<InteractiveObject>() : null;
            var d = tr ? tr.GetComponent<DoorObject>() : null;
            if (!b || !d || tr.name != "DOOR_4_23_25" || b.m_pos != new Vector3Int(23,25,0) ||
                b.SaveID != 116 || d.SaveID != 117 || !tr.gameObject.activeInHierarchy ||
                tr.gameObject.scene.handle != player.gameObject.scene.handle)
            { Stop("forge identity mismatch"); return; }
            while (nextCandidate < StandingCells.Length)
            {
                var cell = StandingCells[nextCandidate++];
                if (map.IsBlock(cell) || map.GetNpcObjectByCell(cell)) continue;
                walkTarget = cell;
                instance.Log.LogInfo($"FIXTURE WALK map={id} from={player.Pos} destination={cell} building=116 door=117");
                __instance.PlayerMoveTo(cell, false);
                return;
            }
            Stop("no remaining unoccupied approach cell");
        }
        catch (Exception ex) { Stop("exception " + ex); }
    }

    public override bool Unload()
    {
        hooks?.UnpatchSelf();
        return true;
    }
}
