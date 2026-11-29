using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.Qa;

[BepInPlugin("local.herosadventure.qa.frames", "Hero QA frame control", "1.0.0")]
[BepInDependency("local.herosadventure.coop.diagnostics")]
public sealed class FrameControl : BasePlugin
{
    private const int Forest = 1400;
    private static ManualLogSource logger;
    private static FieldInfo marker, remoteGrid, mapId;
    private Harmony patch;
    private static int lastFrame = -2, previousMarker, count, warmup, width, height;
    private static Vector3Int local, remote;
    private static bool focused, failed;
    private static double sum;
    private static float maximum;
    private static string version, role;

    public override void Load()
    {
        role = Environment.UserName switch { "HeroHost" => "Host", "HeroJoin" => "Join", _ => null };
        if (role == null || !string.Equals(Paths.GameRootPath, @"C:\HeroDual\" + role, StringComparison.OrdinalIgnoreCase))
            return;
        var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(x => x.GetName().Name == "HerosAdventureCoop.Diagnostics");
        version = assembly.GetName().Version.ToString();
        var visual = assembly.GetType("HerosAdventureCoop.RemoteVisual", true);
        marker = visual.GetField("marker", BindingFlags.NonPublic | BindingFlags.Static);
        remoteGrid = visual.GetField("lastRemoteGrid", BindingFlags.NonPublic | BindingFlags.Static);
        mapId = visual.GetField("mapId", BindingFlags.NonPublic | BindingFlags.Static);
        if (marker?.FieldType != typeof(GameObject) || remoteGrid?.FieldType != typeof(Vector3Int) || mapId?.FieldType != typeof(int))
            throw new InvalidOperationException("Incompatible visual observer fields.");
        var update = AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes);
        var observe = new HarmonyMethod(typeof(FrameControl), nameof(Observe)) { after = new[] { "local.herosadventure.coop.visual" } };
        logger = Log;
        patch = new Harmony("local.herosadventure.qa.frames");
        patch.Patch(update, postfix: observe);
        logger.LogInfo($"FRAME CONTROL READY role={role} plugin={version} map={Forest} warmup=60 window=120");
    }

    private static void Observe(RoamingManager __instance)
    {
        if (failed) return;
        try
        {
            // The co-op postfix creates its marker only after a same-map peer update;
            // it clears this managed field on timeout, map change and inactive roaming.
            if ((int)mapId.GetValue(null) != Forest || GameManager.IsLoadingMap ||
                !RoamingManager.IsRoamingMode || marker.GetValue(null) is not GameObject body || !body ||
                !__instance.player || !__instance.player.gameObject.activeInHierarchy)
            {
                lastFrame = -2;
                return;
            }
            int frame = Time.frameCount;
            if (frame == lastFrame) return;
            int id = body.GetInstanceID();
            var here = __instance.player.Pos;
            var there = (Vector3Int)remoteGrid.GetValue(null);
            bool focus = Application.isFocused;
            if (frame != lastFrame + 1 || id != previousMarker || here != local || there != remote ||
                focus != focused || Screen.width != width || Screen.height != height)
            {
                warmup = 60;
                count = 0;
                sum = maximum = 0;
                previousMarker = id;
                local = here;
                remote = there;
                focused = focus;
                width = Screen.width;
                height = Screen.height;
            }
            lastFrame = frame;
            if (warmup > 0) { --warmup; return; }
            float interval = Time.unscaledDeltaTime;
            sum += interval;
            maximum = Mathf.Max(maximum, interval);
            if (++count < 120) return;
            logger.LogInfo(FormattableString.Invariant($"FRAME CONTROL role={role} plugin={version} map={Forest} peer=True frames={count} firstFrame={frame-count+1} lastFrame={frame} local={local} remote={remote} focused={focused} size={width}x{height} meanFrameMs={1000*sum/count:F2} maxFrameMs={1000*maximum:F2} utc={DateTime.UtcNow:O}"));
            count = 0;
            sum = maximum = 0;
        }
        catch (Exception error)
        {
            failed = true;
            logger.LogWarning($"FRAME CONTROL DISABLED {error.Message}");
        }
    }

    public override bool Unload()
    {
        patch?.UnpatchSelf();
        return true;
    }
}
