using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using WuLin;
using Object = UnityEngine.Object;

namespace HerosAdventureCoop;

internal sealed class NativeRemote
{
    private const string RemoteObjectName = "HeroCoop.RemoteCharacter";
    private static readonly List<GameObject> spawnedRegistry = new();

    private readonly ManualLogSource log;
    private readonly bool diagnostics;
    private readonly AnimationClip[,] clips = new AnimationClip[2, 3];
    private readonly Dictionary<int, Sprite[]> frames = new();
    private readonly Dictionary<int, float[]> frameTimes = new();
    private RuntimeAnimatorController bakedModel, retryModel;
    private int lookups;
    private float nextLookup;
    private readonly Dictionary<string, HashSet<int>> captures = new();
    private readonly Dictionary<string, float> singletonCapture = new();
    private GameObject root;
    private SpriteRenderer renderer, source;
    private RuntimeAnimatorController controller;
    private Camera view;
    private AnimationClip activeClip;
    private readonly RoamingSmoothFollower follower = new();
    private Vector3 goal;
    private Vector3Int grid;
    private RoleAniManager.EStage facing;
    private RoamingLocomotion activeLocomotion;
    private float poseStart;
    private int animationTick = -1, generation, mapId, captureCount;
    private bool walking;

    internal bool HasInstance => root != null;

    internal NativeRemote(ManualLogSource log, bool diagnostics)
    {
        this.log = log;
        this.diagnostics = diagnostics;
    }

    internal void Update(Player player, MapManager map, Vector3Int remoteGrid, Vector3 remoteWorld, int currentMap, RoamingLocomotion peerLocomotion = RoamingLocomotion.Idle)
    {
        if (!player || !player.gameObject.activeInHierarchy || currentMap <= 0)
        {
            Clear();
            return;
        }
        var native = player.m_sprite;
        var animator = player.Ani;
        var model = animator ? animator.runtimeAnimatorController : null;
        if (!native || !native.sprite || !model)
        {
            Clear();
            return;
        }
        if (!root || native != source || model != controller || currentMap != mapId)
        {
            Clear();
            if (!Create(player, native, animator, model, remoteGrid, remoteWorld, currentMap)) return;
        }

        var now = Time.unscaledTime;
        var oldFacing = facing;
        goal = remoteWorld;
        grid = remoteGrid;

        follower.OnSample(currentMap, remoteWorld.x, remoteWorld.y, remoteWorld.z, peerLocomotion, now);
        follower.Step(Time.unscaledDeltaTime, now);

        root.transform.position = new Vector3(follower.CurrentX, follower.CurrentY, follower.CurrentZ);
        if (renderer && source)
        {
            renderer.sortingLayerID = source.sortingLayerID;
            renderer.sortingOrder = source.sortingOrder;
        }

        facing = Direction(new Vector3(follower.FacingDx, follower.FacingDy, 0f), facing);
        var loco = follower.Locomotion;
        var moving = loco != RoamingLocomotion.Idle;
        var back = facing == RoleAniManager.EStage.up || facing == RoleAniManager.EStage.left;

        // v36: Play native Idle (0), Walk (1), or Run (2). If the model exposes a native Run clip,
        // use it directly; otherwise drive Walk at 1.65x run cadence.
        bool hasNativeRun = loco == RoamingLocomotion.Run && clips[back ? 1 : 0, 2] != null;
        int clipSlot = loco == RoamingLocomotion.Idle ? 0 : (hasNativeRun ? 2 : 1);
        float playbackSpeed = (loco == RoamingLocomotion.Run && !hasNativeRun) ? 1.65f : 1.0f;

        var clip = clips[back ? 1 : 0, clipSlot];
        var flip = facing == RoleAniManager.EStage.up || facing == RoleAniManager.EStage.down;
        var changed = clip != activeClip || loco != activeLocomotion || facing != oldFacing;
        if (clip != activeClip || loco != activeLocomotion)
        {
            poseStart = now;
            animationTick = -1;
        }
        walking = moving;
        activeLocomotion = loco;
        activeClip = clip;
        var sampleTime = (moving && clip.length > 0) ? ((now - poseStart) * playbackSpeed) % clip.length : 0f;
        var clipId = clip.GetInstanceID();
        var bodyFrames = frames[clipId];
        var times = frameTimes[clipId];
        var tick = 0;
        if (moving)
            while (tick + 1 < times.Length && times[tick + 1] <= sampleTime) tick++;
        if (changed || tick != animationTick)
        {
            animationTick = tick;
            renderer.sprite = bodyFrames[tick];
        }
        renderer.flipX = flip;
        if (diagnostics) Observe(player, changed);
    }

    private static RoleAniManager.EStage Direction(Vector3 delta, RoleAniManager.EStage previous)
    {
        // WuLin.Role.RoleToTurn, TheLastGame RVA 0xB9BE40.
        if (delta.x >= 0 && delta.y > 0) return RoleAniManager.EStage.up;
        if (delta.x >= 0 && delta.y < 0) return RoleAniManager.EStage.right;
        if (delta.x < 0) return delta.y < 0 ? RoleAniManager.EStage.down : RoleAniManager.EStage.left;
        return previous;
    }

    private bool Create(Player player, SpriteRenderer native, Animator animator, RuntimeAnimatorController model,
        Vector3Int remoteGrid, Vector3 position, int currentMap)
    {
        // Role.Awake resolves both from its "sprite" child; fail closed if the model changes structure.
        if (native.transform != animator.transform || native.transform.parent != player.transform)
            throw new InvalidOperationException("Expected the native sprite and animator on the same direct presentation child.");
        if (!bakedModel || bakedModel != model)
        {
            if (retryModel == model && Time.unscaledTime < nextLookup) return false;
            CollectClips(model);
            if (!BindFrames(native, model)) return false;
        }
        var role = player.transform;
        DestroyOrphans(role.parent, log);
        root = new GameObject(RemoteObjectName);
        spawnedRegistry.Add(root);
        SceneManager.MoveGameObjectToScene(root, player.gameObject.scene);
        root.transform.SetParent(role.parent, false);
        root.transform.localRotation = role.localRotation;
        root.transform.localScale = role.localScale;
        root.layer = player.gameObject.layer;
        root.transform.position = position;
        var visual = new GameObject("sprite");
        visual.transform.SetParent(root.transform, false);
        visual.transform.localPosition = native.transform.localPosition;
        visual.transform.localRotation = native.transform.localRotation;
        visual.transform.localScale = native.transform.localScale;
        visual.layer = native.gameObject.layer;
        renderer = visual.AddComponent<SpriteRenderer>();
        renderer.sharedMaterial = native.sharedMaterial;
        renderer.sortingLayerID = native.sortingLayerID;
        renderer.sortingOrder = native.sortingOrder;
        renderer.spriteSortPoint = native.spriteSortPoint;
        renderer.flipY = native.flipY;
        renderer.maskInteraction = native.maskInteraction;
        var group = player.GetComponent<SortingGroup>();
        if (group && group.enabled)
        {
            var copy = root.AddComponent<SortingGroup>();
            copy.sortingLayerID = group.sortingLayerID;
            copy.sortingOrder = group.sortingOrder;
        }
        source = native;
        controller = model;
        goal = position;
        follower.Reset();
        follower.OnSample(currentMap, position.x, position.y, position.z, false, Time.unscaledTime);
        grid = remoteGrid;
        mapId = currentMap;
        facing = RoleAniManager.EStage.down;
        generation++;
        log.LogInfo($"REMOTE VISUAL SPAWN count={spawnedRegistry.Count} gen={generation} map={mapId} object={root.GetInstanceID()}");
        log.LogInfo($"CHARACTER CREATED gen={generation} map={mapId} object={root.GetInstanceID()} model={model.name} grid={grid} layer={visual.layer} sorting={renderer.sortingLayerID}/{renderer.sortingOrder} clips={clips[0,0].name},{clips[1,0].name},{clips[0,1].name},{clips[1,1].name}");
        return true;
    }

    private void CollectClips(RuntimeAnimatorController model)
    {
        Array.Clear(clips, 0, clips.Length);
        var overrides = model.TryCast<AnimatorOverrideController>();
        var baseModel = overrides ? overrides.runtimeAnimatorController : model;
        if (!baseModel) throw new InvalidOperationException("The native model has no base controller.");
        var names = new List<string>();
        foreach (var original in baseModel.animationClips)
        {
            if (!original) continue;
            var effective = overrides ? overrides[original] : original;
            if (!effective) effective = original;
            names.Add(effective.name);
            Bind(effective.name, effective);
        }
        for (int b = 0; b < 2; b++)
            for (int a = 0; a < 2; a++)
                if (!clips[b, a])
                    throw new InvalidOperationException($"Missing native stand/walk clips on {model.name}. Available: {string.Join(",", names.Distinct().Take(60))}");
    }

    private void Bind(string name, AnimationClip clip)
    {
        if (string.IsNullOrEmpty(name)) return;
        int back = char.ToUpperInvariant(name[0]) switch { 'B' => 1, 'Z' => 0, _ => -1 };
        if (back < 0) return;
        var action = name.Substring(name.LastIndexOf('_') + 1);
        if (action == name) action = name.Substring(1);
        if (action.Equals("stand1", StringComparison.OrdinalIgnoreCase) || action.Equals("Idle", StringComparison.OrdinalIgnoreCase))
            clips[back, 0] = clip;
        if (action.Equals("walk", StringComparison.OrdinalIgnoreCase))
            clips[back, 1] = clip;
        if (action.Equals("run", StringComparison.OrdinalIgnoreCase))
            clips[back, 2] = clip;
    }

    private bool BindFrames(SpriteRenderer native, RuntimeAnimatorController model)
    {
        if (retryModel == model && Time.unscaledTime < nextLookup) return false;
        if (retryModel != model)
        {
            retryModel = model;
            lookups = 0;
        }
        ++lookups;
        var names = new Dictionary<int, string[]>();
        var wanted = new Dictionary<string, List<Sprite>>(StringComparer.Ordinal);
        frames.Clear();
        frameTimes.Clear();
        var requiredClips = new[] { clips[0, 0], clips[1, 0], clips[0, 1], clips[1, 1] };
        foreach (var clip in requiredClips)
        {
            if (!NativeFrameCatalog.TryGet(clip.name, out var keys, out var times) ||
                keys == null || keys.Length == 0 || times == null || keys.Length != times.Length)
                throw new InvalidOperationException($"No audited native sprite track for {model.name}/{clip.name}.");
            names[clip.GetInstanceID()] = keys;
            frameTimes[clip.GetInstanceID()] = times;
            foreach (var key in keys)
                if (!wanted.ContainsKey(key)) wanted.Add(key, new List<Sprite>());
        }
        // The controller already holds these sprite resources. This enumerates resident
        // objects only, without loading a bundle or instantiating a role or an Animator.
        var loaded = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Sprite>());
        foreach (var entry in loaded)
        {
            if (entry && wanted.TryGetValue(entry.name, out var matches))
                matches.Add(entry.Cast<Sprite>());
        }
        foreach (var clip in requiredClips)
        {
            var keys = names[clip.GetInstanceID()];
            var sprites = new Sprite[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var candidates = wanted[keys[i]];
                if (candidates.Count == 1) sprites[i] = candidates[0];
                else if (candidates.Count > 1)
                {
                    // The active original sprite or a unique match in its atlas provides
                    // stronger identity when the same name exists in several bundles.
                    sprites[i] = candidates.Find(s => s == native.sprite);
                    if (!sprites[i])
                    {
                        var inAtlas = candidates.FindAll(s => s.texture == native.sprite.texture);
                        if (inAtlas.Count == 1) sprites[i] = inAtlas[0];
                    }
                }
                if (!sprites[i])
                {
                    var reason = $"clip={clip.name} frame={keys[i]} matches={candidates.Count} loadedSprites={loaded.Length} source={native.sprite.name} texture={native.sprite.texture.name}";
                    if (lookups >= 5) throw new InvalidOperationException("Unresolved native sprite " + reason);
                    log.LogWarning("CHARACTER WAIT " + reason);
                    nextLookup = Time.unscaledTime + 1.5f * lookups;
                    return false;
                }
            }
            frames[clip.GetInstanceID()] = sprites;
            log.LogInfo($"CHARACTER CLIP name={clip.name} keys={keys.Length} distinct={sprites.Select(s => s.GetInstanceID()).Distinct().Count()} first={sprites[0].name} length={clip.length} mode=resident-sprites");
        }
        // Optional native Run clips: resolve resident "<clip.name>_*" sprites dynamically when present.
        for (int b = 0; b < 2; b++)
        {
            var runClip = clips[b, 2];
            if (!runClip) continue;
            string prefix = runClip.name + "_";
            var byName = new SortedDictionary<string, List<Sprite>>(StringComparer.Ordinal);
            foreach (var entry in loaded)
            {
                if (!entry || !entry.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var sp = entry.Cast<Sprite>();
                if (!byName.TryGetValue(sp.name, out var list)) byName[sp.name] = list = new List<Sprite>();
                list.Add(sp);
            }
            var resolved = new List<Sprite>(byName.Count);
            foreach (var kv in byName)
            {
                var pick = kv.Value.Find(s => s.texture == native.sprite.texture) ?? (kv.Value.Count == 1 ? kv.Value[0] : null);
                if (pick) resolved.Add(pick);
            }
            if (resolved.Count >= 2)
            {
                int id = runClip.GetInstanceID();
                var rTimes = new float[resolved.Count];
                float dur = runClip.length > 0f ? runClip.length : 0.6f;
                for (int i = 0; i < resolved.Count; i++) rTimes[i] = dur * i / resolved.Count;
                frames[id] = resolved.ToArray();
                frameTimes[id] = rTimes;
                log.LogInfo($"CHARACTER CLIP name={runClip.name} keys={resolved.Count} first={resolved[0].name} length={runClip.length} mode=dynamic-run-sprites");
            }
            else
            {
                clips[b, 2] = null;
            }
        }
        bakedModel = model;
        nextLookup = 0;
        return true;
    }

    private static string Pixel(Vector3 p) => FormattableString.Invariant($"({p.x:F1},{p.y:F1})");

    private void Observe(Player player, bool changed)
    {
        if (changed)
            log.LogInfo($"CHARACTER POSE gen={generation} map={mapId} pose={(walking ? "walk" : "idle")} face={facing} flipX={renderer.flipX} clip={activeClip.name} grid={grid} localGrid={player.Pos}");
        if (mapId != 1400 && mapId != 5006 || captureCount >= 16) return;
        var mode = walking ? "walk" : "idle";
        var key = $"{mapId}-{mode}";
        if (!captures.TryGetValue(key, out var ids)) captures[key] = ids = new HashSet<int>();
        var sprite = renderer.sprite;
        var singleton = frames[activeClip.GetInstanceID()].Length == 1;
        if (singleton)
        {
            if (singletonCapture.TryGetValue(key, out var lastCapture) && Time.unscaledTime - lastCapture < 0.8f) return;
        }
        else if (ids.Count >= 3 || ids.Contains(sprite.GetInstanceID())) return;
        if (!view || !view.isActiveAndEnabled)
        {
            foreach (var candidate in Camera.allCameras)
            {
                if (!candidate.isActiveAndEnabled || candidate.targetTexture ||
                    (candidate.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
                var point = candidate.WorldToViewportPoint(player.transform.position);
                if (point.z < candidate.nearClipPlane || point.z > candidate.farClipPlane || point.x < 0 || point.x > 1 || point.y < 0 || point.y > 1) continue;
                if (!view || !view.isActiveAndEnabled || candidate.depth < view.depth) view = candidate;
            }
        }
        if (!view) return;
        var bounds = renderer.bounds;
        var low = view.WorldToScreenPoint(bounds.min);
        var high = view.WorldToScreenPoint(bounds.max);
        if (low.x < 0 || low.y < 0 || high.x > Screen.width || high.y > Screen.height) return;
        if (high.x <= low.x || high.y <= low.y) return;
        var local = source.bounds;
        var localLow = view.WorldToScreenPoint(local.min);
        var localHigh = view.WorldToScreenPoint(local.max);
        // The native player can occupy the exact same cell at spawn. Such pixels
        // cannot prove which renderer produced a frame; reserve captures for separation.
        if (low.x < localHigh.x && high.x > localLow.x && low.y < localHigh.y && high.y > localLow.y) return;
        ids.Add(sprite.GetInstanceID());
        if (singleton) singletonCapture[key] = singletonCapture.ContainsKey(key) ? float.PositiveInfinity : Time.unscaledTime;
        var file = $"{++captureCount:D2}-{mapId}-{mode}-{facing}-{ids.Count}.png";
        var directory = Path.Combine(Paths.BepInExRootPath, "coop-diagnostics", "character-qa");
        Directory.CreateDirectory(directory);
        ScreenCapture.CaptureScreenshot(Path.Combine(directory, file));
        log.LogInfo(FormattableString.Invariant($"CHARACTER FRAME gen={generation} map={mapId} pose={mode} face={facing} flipX={renderer.flipX} clip={activeClip.name} sprite={sprite.name} spriteId={sprite.GetInstanceID()} localGrid={player.Pos} remoteGrid={grid} foot={Pixel(view.WorldToScreenPoint(root.transform.position))} target={Pixel(view.WorldToScreenPoint(goal))} localFoot={Pixel(view.WorldToScreenPoint(player.transform.position))} low={Pixel(low)} high={Pixel(high)} localLow={Pixel(localLow)} localHigh={Pixel(localHigh)} size=({Screen.width},{Screen.height}) time={Time.unscaledTime:F3} keys={frames[activeClip.GetInstanceID()].Length} capture={file}"));
    }

    private static int DestroyOrphans(Transform parent, ManualLogSource logger)
    {
        int destroyed = 0;
        var seen = new HashSet<int>();
        try
        {
            for (int i = spawnedRegistry.Count - 1; i >= 0; i--)
            {
                var go = spawnedRegistry[i];
                if (go && seen.Add(go.GetInstanceID()))
                {
                    go.SetActive(false);
                    Object.Destroy(go);
                    destroyed++;
                }
            }
            spawnedRegistry.Clear();

            if (parent)
            {
                for (int i = parent.childCount - 1; i >= 0; i--)
                {
                    var child = parent.GetChild(i);
                    if (child && child.name == RemoteObjectName && seen.Add(child.gameObject.GetInstanceID()))
                    {
                        child.gameObject.SetActive(false);
                        Object.Destroy(child.gameObject);
                        destroyed++;
                    }
                }
            }

            // Scene-wide sweep catches any inactive or reparented orphan across scenes/DontDestroyOnLoad.
            var allTransforms = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Transform>());
            if (allTransforms != null)
            {
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    var obj = allTransforms[i];
                    if (!obj || obj.name != RemoteObjectName) continue;
                    var tr = obj.TryCast<Transform>();
                    if (!tr || !tr.gameObject || !tr.gameObject.scene.IsValid()) continue;
                    if (seen.Add(tr.gameObject.GetInstanceID()))
                    {
                        tr.gameObject.SetActive(false);
                        Object.Destroy(tr.gameObject);
                        destroyed++;
                    }
                }
            }
        }
        catch { }

        if (destroyed > 0)
            logger?.LogInfo($"REMOTE VISUAL DESTROY count={destroyed} remaining=0");
        return destroyed;
    }

    internal void Clear()
    {
        Transform parent = null;
        if (root)
        {
            parent = root.transform ? root.transform.parent : null;
            log.LogInfo($"CHARACTER CLEANED gen={generation} map={mapId} object={root.GetInstanceID()}");
        }
        root = null;
        DestroyOrphans(parent, log);
        renderer = source = null;
        controller = null;
        view = null;
        activeClip = null;
        animationTick = -1;
        mapId = 0;
        walking = false;
        activeLocomotion = RoamingLocomotion.Idle;
        follower.Reset();
    }
}
