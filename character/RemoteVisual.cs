using System;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Net;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WuLin;
using Object = UnityEngine.Object;

namespace HerosAdventureCoop;

internal static class RemoteVisual
{
    private static Harmony hooks;
    private static ManualLogSource log;
    private static GameObject marker;
    private static Camera view;
    private static Texture2D diamond;
    private static RectTransform imageRect;
    private static RawImage image;
    private static float nextProbe;
    private static bool confirmed, sampled;
    private static int lastValidFrame = -1, cameraId, stableEpoch, stableFrames, transitionShots;
    private static float since, sampledAt;
    private static Vector3 screenAnchor;
    private static float forwardDepth;
    private static Transform previousPlayer;
    private static int mapId, sceneId, ghostId, touristId, lastMapId;
    private static int generation;
    private static Vector3 firstPosition, lastLocalWorld;
    private static float lastLocalMovedAt = -10f;
    private static bool movementLogged, failed, hasLastLocalWorld;
    private static RoamingLocomotion lastRemoteLocomotion;
    private static DiamondLink link;
    private static Vector3Int lastRemoteGrid;
    private static int lastRoamingFrame;
    private static NativeRemote character;
    private static bool drawDiamond, characterFailed, qa;
    private static readonly FrameSamples connectedFrames = new FrameSamples();
    private static readonly FrameSamples soloFrames = new FrameSamples();

    internal static void Install(ManualLogSource logger, DiamondLink network = null, bool debugDiamond = false, bool diagnostics = false)
    {
        log = logger;
        link = network;
        drawDiamond = network == null || debugDiamond;
        qa = diagnostics;
        if (network != null)
        {
            character = new NativeRemote(logger, diagnostics);
            BattleRuntime.SameMapPeerCheck = IsPeerFreshOnMap;
        }
        var update = AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes);
        var loadMap = AccessTools.DeclaredMethod(typeof(GameManager), "LoadMap", new[] { typeof(int), typeof(bool), typeof(bool) });
        var gameUpdate = AccessTools.DeclaredMethod(typeof(GameManager), "Update", Type.EmptyTypes);
        if (update == null || loadMap == null)
        {
            log.LogError("VISUAL FAILED: expected lifecycle methods are missing.");
            Stop();
            return;
        }
        hooks = new Harmony("local.herosadventure.coop.visual");
        try
        {
            Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<RoamingOverlay>();
            hooks.Patch(loadMap, prefix: new HarmonyMethod(typeof(RemoteVisual), nameof(BeforeMapLoad)));
            hooks.Patch(update, postfix: new HarmonyMethod(typeof(RemoteVisual), nameof(AfterUpdate)));
            if (gameUpdate != null && network != null)
                hooks.Patch(gameUpdate, postfix: new HarmonyMethod(typeof(RemoteVisual), nameof(AfterGameUpdate)));
            log.LogInfo(link == null ? "VISUAL READY: offline marker hooks installed." : $"NETWORK READY: remote character hooks installed. debugDiamond={debugDiamond}");
        }
        catch (Exception error)
        {
            Stop();
            logger.LogError($"VISUAL FAILED: {error}");
        }
    }

    private static bool HasActiveVisual => marker || (character != null && character.HasInstance);

    private static bool IsPeerFreshOnMap(int expectedMap)
    {
        if (link == null || expectedMap <= 0) return false;
        return link.TryGetRemoteAnyMap(out var remote) && remote.Map == expectedMap;
    }

    private static void BeforeMapLoad(int __0)
    {
        if (failed) return;
        link?.ClearLocal();
        log.LogInfo($"VISUAL LOAD requested={__0} previousMap={mapId} generation={generation}");
        if (link == null && transitionShots < 3)
        {
            try
            {
                foreach (var camera in Camera.allCameras)
                    log.LogInfo($"VISUAL LOAD_CAMERA name={camera.name} id={camera.GetInstanceID()} mask={camera.cullingMask:X8} depth={camera.depth} clear={camera.clearFlags} targetTexture={(bool)camera.targetTexture}");
                Capture($"visual-transition-{++transitionShots}.png");
            }
            catch (Exception error) { log.LogWarning($"Transition capture unavailable: {error.Message}"); }
        }
        Reset("map load");
    }

    private static void AfterGameUpdate()
    {
        if (failed || link == null) return;
        try
        {
            RemoteMapMarker.TickWorldMapFrame(link);
        }
        catch { }
    }

    private static void AfterUpdate(RoamingManager __instance)
    {
        if (failed) return;
        try
        {
            if (link?.Fault is string fault)
            {
                DisableVisual(new InvalidOperationException($"UDP worker stopped: {fault}"));
                return;
            }
            var player = __instance.player;
            if (GameManager.IsLoadingMap || !RoamingManager.IsRoamingMode || !player ||
                !player.gameObject.activeInHierarchy)
            {
                link?.ClearLocal();
                if (HasActiveVisual) Reset($"roaming inactive loading={GameManager.IsLoadingMap} roaming={RoamingManager.IsRoamingMode} playerActive={(player && player.gameObject.activeInHierarchy)}");
                return;
            }
            var map = MapManager.HasInstance ? MapManager.Instance : null;
            if (!map)
            {
                link?.ClearLocal();
                Reset("map unavailable");
                return;
            }
            var playerTransform = player.transform;
            var scene = player.gameObject.scene;
            var currentMap = map.GetCurMapID();
            bool isWorldMap = currentMap > 0 && map.IsWorldMapID(currentMap);
            if (link != null)
                RemoteMapMarker.TickLocalMap(link, map, currentMap, isWorldMap);
            if (link != null && !CoopMapPolicy.IsStandardRoamingMap(currentMap, isWorldMap))
            {
                // On World Map, RemoteMapMarker.TickWorldMapFrame publishes live UIWorldMap.StandTag coords;
                // only ClearLocal() when NOT on an active World Map, while ALWAYS clearing the full-body roaming avatar.
                if (!isWorldMap) link.ClearLocal();
                if (HasActiveVisual) Reset(isWorldMap ? "world-map" : "no active map");
                return;
            }
            var ghost = map.MapRoleGhostRoot;
            var tourist = map.MapTouristRoot;
            var currentGhostId = ghost ? ghost.GetInstanceID() : 0;
            var currentTouristId = tourist ? tourist.GetInstanceID() : 0;
            if (previousPlayer != playerTransform || mapId != currentMap || sceneId != scene.handle ||
                ghostId != currentGhostId || touristId != currentTouristId)
            {
                Reset("map, roots, or player changed");
                characterFailed = false;
                previousPlayer = playerTransform;
                mapId = currentMap;
                sceneId = scene.handle;
                ghostId = currentGhostId;
                touristId = currentTouristId;
            }
            var world = playerTransform.position;
            lastRoamingFrame = Time.frameCount;
            if (link != null)
            {
                var local = player.Pos;
                float nowSec = Time.unscaledTime;
                float dtSec = Time.unscaledDeltaTime;
                float localSpeed = 0f;
                if (hasLastLocalWorld && dtSec > 0.0001f)
                {
                    float dx = world.x - lastLocalWorld.x;
                    float dy = world.y - lastLocalWorld.y;
                    localSpeed = Mathf.Sqrt(dx * dx + dy * dy) / dtSec;
                }
                if (localSpeed >= 0.15f) lastLocalMovedAt = nowSec;
                lastLocalWorld = world;
                hasLastLocalWorld = true;

                bool nativeIsRun = false;
                try
                {
                    nativeIsRun = player.IsRun;
                    if (!nativeIsRun && player.RoleAniManager != null)
                    {
                        var stage = player.RoleAniManager.clipStage;
                        var clipName = player.RoleAniManager.Clip?.name;
                        if ((!string.IsNullOrEmpty(stage) && stage.IndexOf("run", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (!string.IsNullOrEmpty(clipName) && clipName.IndexOf("run", StringComparison.OrdinalIgnoreCase) >= 0))
                            nativeIsRun = true;
                    }
                }
                catch { }

                var localLocomotion = RoamingSmoothFollower.ClassifySenderLocomotion(
                    localSpeed,
                    nowSec - lastLocalMovedAt,
                    nativeIsRun);
                link.Publish(currentMap, local.x, local.y, local.z, world.x, world.y, world.z, (byte)localLocomotion);
                if (!link.TryGetRemote(currentMap, out var remote) ||
                    remote.Map != currentMap ||
                    !MapProjection.TryCellWorld(map, remote.X, remote.Y, remote.Z, out var cellWorld))
                {
                    if (HasActiveVisual) Reset("remote unavailable on this map");
                    if (qa) soloFrames.Record(log, false, 0);
                    return;
                }
                world = remote.HasWorld
                    ? new Vector3(
                        RoamingSmoothFollower.Dequantize(remote.Wx.Value),
                        RoamingSmoothFollower.Dequantize(remote.Wy.Value),
                        remote.Wz.HasValue ? RoamingSmoothFollower.Dequantize(remote.Wz.Value) : cellWorld.z)
                    : cellWorld;
                lastRemoteLocomotion = (RoamingLocomotion)remote.Locomotion;
                var remoteGrid = new Vector3Int(remote.X, remote.Y, remote.Z);
                if (!marker || remoteGrid != lastRemoteGrid)
                    log.LogInfo($"NETWORK REMOTE map={currentMap} localGrid={local} remoteGrid={remoteGrid} remoteWorld={world}");
                lastRemoteGrid = remoteGrid;
            }
            if (!marker)
            {
                Reset("marker lost");
                var camera = Camera.main;
                Create(scene);
                marker.layer = player.gameObject.layer;
                firstPosition = playerTransform.position;
                generation++;
                if (__instance.player != player || Camera.main != camera)
                    throw new InvalidOperationException("Native player or main camera changed during marker sampling.");
                log.LogInfo($"VISUAL CREATED generation={generation} map={mapId} grid={player.Pos} ghost={ghostId} tourist={touristId} camera={(camera ? camera.GetInstanceID() : 0)}");
                if (generation > 1 && lastMapId != currentMap)
                    log.LogInfo($"VISUAL MAP_CHANGED from={lastMapId} to={currentMap}");
                lastMapId = currentMap;
            }

            if (character != null && !characterFailed)
            {
                long start = qa ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                try
                {
                    character.Update(player, map, lastRemoteGrid, world, currentMap, lastRemoteLocomotion);
                }
                catch (Exception error)
                {
                    characterFailed = true;
                    log.LogError($"CHARACTER DISABLED map={currentMap}: {error}");
                    character.Clear();
                }
                if (qa) connectedFrames.Record(log, true, System.Diagnostics.Stopwatch.GetTimestamp() - start);
            }
            if (drawDiamond) UpdateProjection(world, playerTransform.position);
            if (link == null && !movementLogged && (world - firstPosition).sqrMagnitude > 0.01f)
            {
                movementLogged = true;
                log.LogInfo($"VISUAL POSITION_OBSERVED generation={generation} map={mapId} grid={player.Pos}");
            }
        }
        catch (Exception error)
        {
            DisableVisual(error);
        }
    }

    private static void UpdateProjection(Vector3 world, Vector3 localPlayer)
    {
        var sample = Time.unscaledTime >= nextProbe;
        if (sample)
        {
            nextProbe = Time.unscaledTime + 4f;
            view = null;
            foreach (var candidate in Camera.allCameras)
            {
                var point = candidate.WorldToViewportPoint(localPlayer);
                bool eligible = candidate.isActiveAndEnabled && !candidate.targetTexture &&
                    (candidate.cullingMask & (1 << marker.layer)) != 0 &&
                    candidate.farClipPlane > Mathf.Max(0f, candidate.nearClipPlane) &&
                    point.z > candidate.nearClipPlane && point.z < candidate.farClipPlane &&
                    point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
                log.LogInfo($"VISUAL CAMERA name={candidate.name} id={candidate.GetInstanceID()} active={candidate.isActiveAndEnabled} mask={candidate.cullingMask:X8} depth={candidate.depth} clear={candidate.clearFlags} targetTexture={(bool)candidate.targetTexture} viewport={point} eligible={eligible}");
                if (eligible && (!view || candidate.depth < view.depth)) view = candidate;
            }
        }
        if (!view || !view.isActiveAndEnabled)
        {
            Invalidate();
            if (sample) log.LogInfo($"VISUAL WAIT generation={generation} map={mapId} scene={sceneId} reason=no eligible display camera layer={marker.layer}");
            return;
        }
        var screen = view.WorldToScreenPoint(world);
        var rect = view.pixelRect;
        var near = view.nearClipPlane;
        var far = view.farClipPlane;
        if (sample)
            log.LogInfo(FormattableString.Invariant($"VISUAL SELECTED camera={view.GetInstanceID()} position={view.transform.position} forward={view.transform.forward} near={near:R} far={far:R} orthographic={view.orthographic}"));
        if (!(far > Mathf.Max(0f, near)) || rect.width <= 44 || rect.height <= 44 ||
            screen.z <= near || screen.z >= far ||
            !rect.Contains(new Vector2(screen.x, screen.y)))
        {
            Invalidate();
            return;
        }
        // Project a camera-facing, pixel-sized diamond beside the observed player.
        float offset = screen.x + 66 < rect.xMax ? 44f : -44f;
        // Orthographic 2D cameras can straddle zero. Anchor XY to the player
        // even then, but choose depth strictly inside the forward clip interval.
        var forwardNear = Mathf.Max(0f, near);
        var frontDepth = Mathf.Lerp(forwardNear, far, 0.001f);
        var depth = screen.z > forwardNear ? Mathf.Min(screen.z, frontDepth) : frontDepth;
        var center = link != null ? new Vector3(screen.x, screen.y, depth) :
            new Vector3(Mathf.Clamp(screen.x + offset, rect.xMin + 22, rect.xMax - 22),
                Mathf.Clamp(screen.y + 12f, rect.yMin + 22, rect.yMax - 22), depth);
        var origin = view.ScreenToWorldPoint(center);
        var projected = view.WorldToScreenPoint(origin);
        var cameraDepth = Vector3.Dot(origin - view.transform.position, view.transform.forward);
        // Leave room for every diamond vertex plus its stroke. Check the
        // reconstructed point, not just the request passed to ScreenToWorldPoint.
        if (!(projected.z > forwardNear && projected.z < far && cameraDepth > forwardNear && cameraDepth < far &&
              projected.x >= rect.xMin + 18 && projected.x <= rect.xMax - 18 &&
              projected.y >= rect.yMin + 21 && projected.y <= rect.yMax - 21 &&
              Mathf.Abs(projected.x - center.x) <= 1 && Mathf.Abs(projected.y - center.y) <= 1))
        {
            Invalidate();
            if (sample) log.LogInfo($"VISUAL WAIT camera={view.GetInstanceID()} requested={center} projected={projected} cameraDepth={cameraDepth} reason=outside forward frustum");
            return;
        }

        int frame = Time.frameCount;
        int selected = view.GetInstanceID();
        if (lastValidFrame < frame - 1 || cameraId != selected || lastValidFrame < 0)
        {
            stableEpoch++;
            stableFrames = 0;
            since = Time.unscaledTime;
            sampled = false;
        }
        if (lastValidFrame != frame) stableFrames++;
        lastValidFrame = frame;
        cameraId = selected;
        screenAnchor = projected;
        forwardDepth = cameraDepth;
    }

    private static void Invalidate()
    {
        lastValidFrame = -1;
        sampled = false;
    }

    internal static void UpdateCanvas()
    {
        if (failed) return;
        try
        {
            if (link != null && lastRoamingFrame != Time.frameCount)
            {
                link.ClearLocal();
                Reset("roaming update stopped");
                return;
            }
            if (!drawDiamond || !image) return;
            bool show = lastValidFrame == Time.frameCount && view && !GameManager.IsLoadingMap && RoamingManager.IsRoamingMode;
            image.enabled = show;
            if (!show) return;
            var position = new Vector2(Mathf.Round(screenAnchor.x), Mathf.Round(screenAnchor.y));
            imageRect.anchoredPosition = position;
            if (link != null) return;
            if (confirmed || !movementLogged || stableFrames < 30 || Time.unscaledTime - since < 4f) return;
            if (!sampled)
            {
                Capture("visual-roaming.png");
                log.LogInfo($"VISUAL ROAMING generation={generation} map={mapId} epoch={stableEpoch} frame={Time.frameCount} stableMs={Mathf.FloorToInt((Time.unscaledTime - since) * 1000f)} x={position.x:F0} y={position.y:F0}");
                sampledAt = Time.unscaledTime;
                sampled = true;
            }
            if (Time.unscaledTime - sampledAt < 3f || !Input.GetMouseButtonDown(0)) return;
            var mouse = Input.mousePosition;
            if (Mathf.Abs(mouse.x - position.x) > 18 || Mathf.Abs(mouse.y - position.y) > 19) return;
            Capture("visual-sighting.png");
            confirmed = true;
            log.LogInfo(FormattableString.Invariant($"VISUAL SIGHTING generation={generation} map={mapId} operator=diamondClick moved=true x={position.x:F0} y={position.y:F0} camera={cameraId} cameraDepth={forwardDepth:R} projectedZ={screenAnchor.z:R} near={view.nearClipPlane:R} far={view.farClipPlane:R} epoch={stableEpoch} frame={Time.frameCount} stableMs={Mathf.FloorToInt((Time.unscaledTime - since) * 1000f)}"));
        }
        catch (Exception error) { DisableVisual(error); }
    }

    private static void DisableVisual(Exception error)
    {
        failed = true;
        link?.Dispose();
        link = null;
        log.LogError($"VISUAL DISABLED: {error}");
        try { Reset("prototype disabled"); }
        catch (Exception cleanup) { log.LogWarning($"Visual cleanup: {cleanup.Message}"); }
    }
    private static void Capture(string filename) =>
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(BepInEx.Paths.GameRootPath, filename));

    private static void Create(Scene scene)
    {
        marker = new GameObject(link == null ? "Coop Guest Visual (offline)" : "Coop Remote Presentation");
        marker.SetActive(false);
        SceneManager.MoveGameObjectToScene(marker, scene);
        marker.AddComponent<RoamingOverlay>();
        if (!drawDiamond)
        {
            marker.SetActive(true);
            return;
        }
        var canvas = marker.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32767;
        var child = new GameObject("Roaming diamond");
        child.transform.SetParent(marker.transform, false);
        imageRect = child.AddComponent<RectTransform>();
        imageRect.anchorMin = imageRect.anchorMax = Vector2.zero;
        imageRect.sizeDelta = new Vector2(35, 37);
        image = child.AddComponent<RawImage>();
        image.raycastTarget = false;
        image.enabled = false;
        if (!diamond)
        {
            diamond = new Texture2D(35, 37, TextureFormat.RGBA32, false);
            diamond.filterMode = FilterMode.Point;
            for (int row = 0; row < 37; row++)
            {
                float edge = 15f * (1f - Mathf.Abs(row - 18) / 18f);
                for (int col = 0; col < 35; col++)
                    diamond.SetPixel(col, row, Mathf.Abs(Mathf.Abs(col - 17) - edge) <= 2f ? Color.cyan : Color.clear);
            }
            diamond.Apply(false, true);
        }
        image.texture = diamond;
        marker.SetActive(true);
    }
    private static void Reset(string reason)
    {
        character?.Clear();
        if (marker)
        {
            marker.SetActive(false);
            Object.Destroy(marker);
            log.LogInfo($"VISUAL CLEANED generation={generation} reason={reason}");
        }
        Invalidate();
        marker = null;
        image = null;
        imageRect = null;


        view = null;
        nextProbe = 0f;
        movementLogged = false;
    }

    internal static void Stop()
    {
        BattleRuntime.SameMapPeerCheck = null;
        RemoteMapMarker.Clear();
        link?.Dispose();
        link = null;
        if (hooks == null) return;
        hooks.UnpatchSelf();
        hooks = null;
        Reset("plugin unload");
        character = null;
        if (diamond) Object.Destroy(diamond);
        diamond = null;
    }
}



public sealed class RoamingOverlay : MonoBehaviour
{
    public RoamingOverlay(IntPtr pointer) : base(pointer) { }
    public void LateUpdate() => RemoteVisual.UpdateCanvas();
}


