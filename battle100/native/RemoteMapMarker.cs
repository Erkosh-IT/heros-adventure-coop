using System;
using HerosAdventureCoop.Net;
using UnityEngine;
using UnityEngine.UI;
using WuLin;
using Object = UnityEngine.Object;

namespace HerosAdventureCoop;

// v40+v41: Partner location markers on Local Map (MapManager.UIMapView) and smooth live
// partner head-icon on World Map (UIWorldMap.StandTag space) driven by RoamingSmoothFollower.
internal static class RemoteMapMarker
{
    private const string LocalPinName = "HeroCoop.LocalMapPartnerPin";
    private const string WorldPinName = "HeroCoop.WorldMapPartnerPin";
    private const string WorldRemoteName = "HeroCoop.WorldMapRemote";

    private static Texture2D pinTexture;
    private static GameObject localCanvasGo;
    private static RectTransform localPinRect;
    private static RawImage localPinImage;

    private static GameObject worldPinGo;
    private static Transform lastWorldPinParent;

    private static GameObject worldRemoteGo;
    private static RectTransform worldRemoteRect;
    private static Transform lastWorldRemoteParent;
    private static readonly RoamingSmoothFollower worldMapFollower = new(snapDistance: 250f);

    private static Vector3 lastLocalWmPos;
    private static bool hasLastLocalWmPos;
    private static float lastLocalWmMovedAt = -10f;

    // Called every frame from GameManager.Update postfix so World Map sync works smoothly
    // even when RoamingManager.Update is inactive while traveling on UIWorldMap.
    internal static void TickWorldMapFrame(DiamondLink link)
    {
        if (link == null)
        {
            HideWorldPin();
            HideWorldRemote();
            return;
        }

        UIWorldMap worldMap = null;
        bool worldMapOpen = false;
        try
        {
            if (UIWorldMapManager.HasInstance() && UIWorldMapManager.IsShowing() && UIWorldMapManager.Instance != null)
            {
                worldMap = UIWorldMapManager.Instance.GetCurMap();
                worldMapOpen = worldMap != null && worldMap.gameObject != null && worldMap.gameObject.activeInHierarchy;
            }
        }
        catch { worldMapOpen = false; worldMap = null; }

        if (!worldMapOpen || worldMap == null)
        {
            hasLastLocalWmPos = false;
            HideWorldPin();
            HideWorldRemote();
            return;
        }

        int wmId = 1;
        try
        {
            if (worldMap.worldMapID > 0) wmId = worldMap.worldMapID;
            else if (MapManager.HasInstance && MapManager.Instance.GetCurMapID() > 0)
                wmId = MapManager.Instance.GetCurMapID();
        }
        catch { }

        // Publish our live World Map StandTag localPosition at ~28Hz via DiamondLink.
        try
        {
            var standTag = worldMap.StandTag;
            if (standTag != null)
            {
                Vector3 lp = standTag.localPosition;
                float nowSec = Time.unscaledTime;
                float dtSec = Time.unscaledDeltaTime;
                float speed = 0f;
                if (hasLastLocalWmPos && dtSec > 0.0001f)
                {
                    float dx = lp.x - lastLocalWmPos.x;
                    float dy = lp.y - lastLocalWmPos.y;
                    speed = Mathf.Sqrt(dx * dx + dy * dy) / dtSec;
                }
                if (speed >= 2.0f) lastLocalWmMovedAt = nowSec;
                lastLocalWmPos = lp;
                hasLastLocalWmPos = true;

                byte loco = (nowSec - lastLocalWmMovedAt <= 0.16f) ? (byte)RoamingLocomotion.Run : (byte)RoamingLocomotion.Idle;
                link.Publish(wmId, Mathf.RoundToInt(lp.x), Mathf.RoundToInt(lp.y), 0, lp.x, lp.y, lp.z, loco);
            }
        }
        catch { }

        // Render partner on World Map:
        // Case A: Partner is ALSO on this World Map -> smooth gliding head-icon via RoamingSmoothFollower.
        // Case B: Partner is inside a standard roaming map -> P2 pin on that city/location node.
        if (!link.TryGetRemoteAnyMap(out var remoteAny) || remoteAny.Map <= 0)
        {
            HideWorldPin();
            HideWorldRemote();
            return;
        }

        if (remoteAny.Map == wmId && remoteAny.HasWorld)
        {
            HideWorldPin();
            UpdateWorldMapSmoothRemote(worldMap, wmId, remoteAny);
        }
        else
        {
            HideWorldRemote();
            UpdateWorldMapPin(worldMap, remoteAny.Map);
        }
    }

    internal static void TickLocalMap(DiamondLink link, MapManager map, int currentMap, bool isWorldMap)
    {
        if (link == null || map == null || isWorldMap)
        {
            HideLocalPin();
            return;
        }

        bool localMapOpen = false;
        GameObject uiMapView = null;
        try
        {
            uiMapView = map.UIMapView;
            localMapOpen = uiMapView != null && uiMapView.activeInHierarchy;
        }
        catch { localMapOpen = false; uiMapView = null; }

        bool peerFresh = link.TryGetRemote(currentMap, out var remoteSame);
        var mode = CoopMapMarkerPolicy.Evaluate(peerFresh, peerFresh ? remoteSame.Map : null, currentMap, isWorldMap, localMapOpen, false);
        if (mode == CoopMapMarkerMode.LocalMap)
            UpdateLocalMapPin(uiMapView, map, remoteSame);
        else
            HideLocalPin();
    }

    private static void UpdateWorldMapSmoothRemote(UIWorldMap worldMap, int wmId, GridPosition remote)
    {
        try
        {
            var standTag = worldMap.StandTag;
            var parent = standTag != null ? standTag.parent : null;
            if (parent == null) { HideWorldRemote(); return; }

            float tx = RoamingSmoothFollower.Dequantize(remote.Wx.Value);
            float ty = RoamingSmoothFollower.Dequantize(remote.Wy.Value);
            float tz = remote.Wz.HasValue ? RoamingSmoothFollower.Dequantize(remote.Wz.Value) : standTag.localPosition.z;
            float nowSec = Time.unscaledTime;

            worldMapFollower.OnSample(wmId, tx, ty, tz, (RoamingLocomotion)remote.Locomotion, nowSec);
            worldMapFollower.Step(Time.unscaledDeltaTime, nowSec);

            if (worldRemoteGo == null)
            {
                worldRemoteGo = new GameObject(WorldRemoteName);
                worldRemoteRect = worldRemoteGo.AddComponent<RectTransform>();
                worldRemoteRect.sizeDelta = new Vector2(36f, 36f);

                // Try copying the player's World Map head portrait with a distinct cyan tint,
                // overlaid with the crisp "P2" badge so both players are unmistakable.
                bool copiedHead = false;
                try
                {
                    var headRect = worldMap.imgHead;
                    var headImg = headRect != null ? headRect.GetComponent<Image>() : null;
                    if (headImg != null && headImg.sprite != null)
                    {
                        var portraitGo = new GameObject("Portrait");
                        portraitGo.transform.SetParent(worldRemoteGo.transform, false);
                        var pRect = portraitGo.AddComponent<RectTransform>();
                        pRect.anchorMin = Vector2.zero;
                        pRect.anchorMax = Vector2.one;
                        pRect.offsetMin = Vector2.zero;
                        pRect.offsetMax = Vector2.zero;
                        var pImg = portraitGo.AddComponent<Image>();
                        pImg.sprite = headImg.sprite;
                        pImg.color = new Color(0.75f, 0.96f, 1.0f, 0.95f);
                        pImg.raycastTarget = false;
                        copiedHead = true;
                    }
                }
                catch { }

                var badgeGo = new GameObject("Badge");
                badgeGo.transform.SetParent(worldRemoteGo.transform, false);
                var bRect = badgeGo.AddComponent<RectTransform>();
                bRect.anchorMin = bRect.anchorMax = new Vector2(0.5f, 0.5f);
                bRect.sizeDelta = copiedHead ? new Vector2(22f, 22f) : new Vector2(28f, 28f);
                bRect.anchoredPosition = copiedHead ? new Vector2(12f, 14f) : Vector2.zero;
                var bImg = badgeGo.AddComponent<RawImage>();
                bImg.texture = GetPinTexture();
                bImg.raycastTarget = false;
            }

            if (lastWorldRemoteParent != parent)
            {
                worldRemoteGo.transform.SetParent(parent, false);
                worldRemoteRect.anchorMin = standTag.anchorMin;
                worldRemoteRect.anchorMax = standTag.anchorMax;
                worldRemoteRect.localScale = Vector3.one;
                lastWorldRemoteParent = parent;
            }

            worldRemoteRect.localPosition = new Vector3(worldMapFollower.CurrentX, worldMapFollower.CurrentY, standTag.localPosition.z);
            if (!worldRemoteGo.activeSelf) worldRemoteGo.SetActive(true);
        }
        catch
        {
            HideWorldRemote();
        }
    }

    private static void UpdateWorldMapPin(UIWorldMap worldMap, int peerMapId)
    {
        try
        {
            if (worldMap == null || peerMapId <= 0) { HideWorldPin(); return; }
            var targetIcon = worldMap.FindTargetIcon(peerMapId);
            if (targetIcon == null) { HideWorldPin(); return; }

            if (worldPinGo == null)
            {
                worldPinGo = new GameObject(WorldPinName);
                var rect = worldPinGo.AddComponent<RectTransform>();
                rect.sizeDelta = new Vector2(28f, 28f);
                var img = worldPinGo.AddComponent<RawImage>();
                img.texture = GetPinTexture();
                img.raycastTarget = false;
            }

            if (lastWorldPinParent != targetIcon)
            {
                worldPinGo.transform.SetParent(targetIcon, false);
                var rect = worldPinGo.GetComponent<RectTransform>();
                if (rect != null)
                {
                    rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition = new Vector2(0f, 26f);
                    rect.localScale = Vector3.one;
                }
                lastWorldPinParent = targetIcon;
            }
            if (!worldPinGo.activeSelf) worldPinGo.SetActive(true);
        }
        catch
        {
            HideWorldPin();
        }
    }

    private static void UpdateLocalMapPin(GameObject uiMapView, MapManager map, GridPosition remote)
    {
        try
        {
            if (!MapProjection.TryCellWorld(map, remote.X, remote.Y, remote.Z, out var cellWorld))
            {
                HideLocalPin();
                return;
            }
            Vector3 world = remote.HasWorld
                ? new Vector3(
                    RoamingSmoothFollower.Dequantize(remote.Wx.Value),
                    RoamingSmoothFollower.Dequantize(remote.Wy.Value),
                    remote.Wz.HasValue ? RoamingSmoothFollower.Dequantize(remote.Wz.Value) : cellWorld.z)
                : cellWorld;

            Camera mapCam = null;
            if (uiMapView != null)
                mapCam = uiMapView.GetComponentInChildren<Camera>(false);
            if (mapCam == null || !mapCam.isActiveAndEnabled)
                mapCam = Camera.main;
            if (mapCam == null || !mapCam.isActiveAndEnabled)
            {
                HideLocalPin();
                return;
            }

            Vector3 screen = mapCam.WorldToScreenPoint(world);
            if (screen.z <= 0f || screen.x < 0f || screen.x > Screen.width || screen.y < 0f || screen.y > Screen.height)
            {
                HideLocalPin();
                return;
            }

            EnsureLocalPin();
            if (localPinRect != null && localPinImage != null)
            {
                localPinRect.anchoredPosition = new Vector2(Mathf.Round(screen.x), Mathf.Round(screen.y + 14f));
                localPinImage.enabled = true;
            }
        }
        catch
        {
            HideLocalPin();
        }
    }

    private static void EnsureLocalPin()
    {
        if (localCanvasGo != null && localPinRect != null && localPinImage != null) return;
        localCanvasGo = new GameObject(LocalPinName);
        Object.DontDestroyOnLoad(localCanvasGo);
        var canvas = localCanvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;

        var child = new GameObject("Pin");
        child.transform.SetParent(localCanvasGo.transform, false);
        localPinRect = child.AddComponent<RectTransform>();
        localPinRect.anchorMin = localPinRect.anchorMax = Vector2.zero;
        localPinRect.sizeDelta = new Vector2(26f, 26f);
        localPinImage = child.AddComponent<RawImage>();
        localPinImage.texture = GetPinTexture();
        localPinImage.raycastTarget = false;
        localPinImage.enabled = false;
    }

    private static Texture2D GetPinTexture()
    {
        if (pinTexture != null) return pinTexture;
        const int size = 24;
        pinTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        pinTexture.hideFlags = HideFlags.HideAndDontSave;
        pinTexture.filterMode = FilterMode.Point;
        var border = new Color(0.05f, 0.12f, 0.18f, 0.95f);
        var fill = new Color(0.15f, 0.92f, 1.0f, 0.96f);
        var glyph = Color.black;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - 11.5f;
                float dy = y - 11.5f;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (dist > 11.2f) pinTexture.SetPixel(x, y, Color.clear);
                else if (dist > 9.0f) pinTexture.SetPixel(x, y, border);
                else pinTexture.SetPixel(x, y, fill);
            }
        }

        string[] pGlyph = { "11110", "10001", "10001", "11110", "10000", "10000", "10000" };
        string[] twoGlyph = { "01110", "10001", "00001", "00110", "01000", "10000", "11111" };
        for (int row = 0; row < 7; row++)
        {
            int py = 14 - row;
            for (int col = 0; col < 5; col++)
            {
                if (pGlyph[row][col] == '1') pinTexture.SetPixel(6 + col, py, glyph);
                if (twoGlyph[row][col] == '1') pinTexture.SetPixel(13 + col, py, glyph);
            }
        }
        pinTexture.Apply(false, true);
        return pinTexture;
    }

    private static void HideLocalPin()
    {
        if (localPinImage != null) localPinImage.enabled = false;
    }

    private static void HideWorldPin()
    {
        if (worldPinGo != null && worldPinGo.activeSelf)
            worldPinGo.SetActive(false);
    }

    private static void HideWorldRemote()
    {
        if (worldRemoteGo != null && worldRemoteGo.activeSelf)
            worldRemoteGo.SetActive(false);
        worldMapFollower.Reset();
    }

    internal static void Clear()
    {
        try
        {
            if (localCanvasGo != null) Object.Destroy(localCanvasGo);
            if (worldPinGo != null) Object.Destroy(worldPinGo);
            if (worldRemoteGo != null) Object.Destroy(worldRemoteGo);
        }
        catch { }
        localCanvasGo = null;
        localPinRect = null;
        localPinImage = null;
        worldPinGo = null;
        lastWorldPinParent = null;
        worldRemoteGo = null;
        worldRemoteRect = null;
        lastWorldRemoteParent = null;
        hasLastLocalWmPos = false;
        worldMapFollower.Reset();
    }
}
