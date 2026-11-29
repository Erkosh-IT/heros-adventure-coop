using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using GameData;
using UnityEngine;
using WuLin;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]

namespace HerosAdventure.DevTools;

[BepInPlugin("local.herosadventure.devtools", "Hero's Adventure DevTools", "1.0.0")]
public sealed class DevToolsPlugin : BasePlugin
{
    internal static ManualLogSource LogSource;

    public override void Load()
    {
        LogSource = Log;
        AddComponent<DevToolsOverlay>();
        Log.LogInfo("DevTools loaded. Press F9 in-game to toggle overlay, Ctrl+F11 to toggle native ConsoleUI.");
    }
}

public sealed class DevToolsOverlay : MonoBehaviour
{
    private const int MaxDisplayedRows = 60;
    private const float WindowWidth = 600f;
    private const float WindowHeight = 520f;
    private const float HeaderHeight = 28f;

    private sealed class MapEntry
    {
        public int Id;
        public string Name;
        public bool IsWorldMap;
        public string SearchKey;
    }

    private sealed class ItemEntry
    {
        public int Id;
        public string RawName;
        public string DisplayName;
        public string Category;
        public string SearchKey;
        public bool LocalizedResolved;
    }

    public DevToolsOverlay(IntPtr ptr) : base(ptr) { }

    private bool visible;
    private int activeTab;
    private Rect windowRect = new(40f, 40f, WindowWidth, WindowHeight);
    private bool dragging;
    private Vector2 dragOffset;

    private string mapSearch = "";
    private string manualX = "";
    private string manualY = "";
    private Vector2 mapScroll;

    private string itemSearch = "";
    private int giveQuantity = 1;
    private Vector2 itemScroll;

    private sealed class StatDef
    {
        public string Key;
        public string Label;
        public bool IsRate;
    }

    private int statDelta = 10;
    private string customStatKey = "";
    private Vector2 statScroll;
    private List<StatDef> statDefinitions;

    private static string SafeProp(Func<string> getter, string fallback)
    {
        try
        {
            string val = getter();
            return !string.IsNullOrEmpty(val) ? val : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private List<StatDef> GetStatDefinitions()
    {
        if (statDefinitions != null && statDefinitions.Count > 0) return statDefinitions;
        var list = new List<StatDef>(30);
        void Add(Func<string> getter, string fallback, string label, bool isRate = false)
        {
            string key = SafeProp(getter, fallback);
            if (!string.IsNullOrEmpty(key))
                list.Add(new StatDef { Key = key, Label = label, IsRate = isRate });
        }

        Add(() => CharacterPropStr.chaStr, "臂力", "Strength (Сила)");
        Add(() => CharacterPropStr.chaCon, "体质", "Constitution (Телосложение)");
        Add(() => CharacterPropStr.chaDex, "敏捷", "Dexterity (Ловкость)");
        Add(() => CharacterPropStr.chaInt, "悟性", "Intelligence (Интеллект)");
        Add(() => CharacterPropStr.chaLuc, "福缘", "Luck (Удача)");
        Add(() => CharacterPropStr.hp, "生命", "Max HP (Макс. Здоровье)");
        Add(() => CharacterPropStr.ep, "内力", "Max EP (Макс. Внутр. сила)");
        Add(() => CharacterPropStr.ap, "攻击", "Attack (Атака)");
        Add(() => CharacterPropStr.dp, "防御", "Defence (Защита)");
        Add(() => CharacterPropStr.tecLight, "轻功", "Lightness (Лёгкость)");
        Add(() => "集气速度", "集气速度", "Speed (Скорость хода)");
        Add(() => "移动", "移动", "Move Range (Дальность хода)");
        Add(() => CharacterPropStr.tecCrit, "暴击", "Crit % (Крит)", isRate: true);
        Add(() => CharacterPropStr.tecPrec, "命中", "Hit % (Меткость)", isRate: true);
        Add(() => CharacterPropStr.tecDodge, "闪避", "Dodge % (Уклонение)", isRate: true);
        Add(() => CharacterPropStr.tecParry, "格挡", "Parry % (Блок)", isRate: true);
        Add(() => CharacterPropStr.tecDoubleStrike, "连击", "Combo % (Комбо)", isRate: true);
        Add(() => CharacterPropStr.tecCounterAttack, "反击", "Counter % (Контратака)", isRate: true);
        Add(() => CharacterPropStr.tecAntiCrit, "抗暴", "Anti-Crit % (Антикрит)", isRate: true);
        Add(() => CharacterPropStr.tecMelee, "拳掌", "Fist (Кулаки)");
        Add(() => CharacterPropStr.tecSword, "御剑", "Sword (Меч)");
        Add(() => CharacterPropStr.tecBlade, "耍刀", "Blade (Сабля)");
        Add(() => CharacterPropStr.tecLongWep, "长兵", "Polearm (Копьё)");
        Add(() => CharacterPropStr.tecShortWep, "短兵", "Short Weapon (Кинжал/Веер)");
        Add(() => CharacterPropStr.tecMusical, "乐器", "Music (Музыка)");
        Add(() => CharacterPropStr.tecHidWep, "暗器", "Hidden Weapon (Метательное)");
        Add(() => CharacterPropStr.tecPoison, "毒术", "Poison (Яд)");
        Add(() => CharacterPropStr.tecHeal, "医术", "Medicine (Медицина)");
        Add(() => CharacterPropStr.kungfuSense, "武学常识", "Martial Lore (Знание БИ)");
        Add(() => CharacterPropStr.battlePower, "实战能力", "Combat Exp (Боевой опыт)");

        statDefinitions = list;
        return statDefinitions;
    }

    private string consoleCommand = "";
    private string statusMessage = "Ready.";

    private readonly List<MapEntry> mapCatalog = new();
    private bool mapCatalogLoaded;

    private readonly List<ItemEntry> itemCatalog = new();
    private bool itemCatalogLoaded;

    private bool hasPendingManualPos;
    private int pendingMapId;
    private Vector3Int pendingPos;
    private float pendingExpireAt;

    private GUIStyle boxStyle;
    private GUIStyle headerStyle;
    private GUIStyle tabStyle;
    private GUIStyle tabActiveStyle;
    private GUIStyle rowLabelStyle;
    private GUIStyle statusStyle;
    private Texture2D darkBgTex;
    private Texture2D headerBgTex;
    private Texture2D tabActiveTex;
    private bool stylesReady;

    private static bool IsInGame()
    {
        try
        {
            return GameManager.Instance != null;
        }
        catch { return false; }
    }

    private void Update()
    {
        try
        {
            if (Input.GetKeyDown(KeyCode.F9))
            {
                if (IsInGame())
                {
                    visible = !visible;
                    if (visible) EnsureCatalogsLoaded();
                }
                else
                {
                    visible = false;
                }
            }

            if (Input.GetKeyDown(KeyCode.F11) &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
            {
                if (IsInGame()) ToggleNativeConsole();
            }

            if (visible && !IsInGame())
                visible = false;

            if (hasPendingManualPos)
                TickPendingManualPosition();
        }
        catch (Exception e)
        {
            DevToolsPlugin.LogSource?.LogWarning("Update error: " + e.GetBaseException().Message);
        }
    }

    private void TickPendingManualPosition()
    {
        if (Time.unscaledTime > pendingExpireAt)
        {
            hasPendingManualPos = false;
            return;
        }
        if (GameManager.IsLoadingMap || !RoamingManager.HasInstance || !RoamingManager.IsRoamingMode)
            return;
        if (!MapManager.HasInstance || MapManager.Instance.GetCurMapID() != pendingMapId)
            return;
        var player = RoamingManager.Instance.player;
        if (player == null) return;

        try
        {
            player.UpdatePos(pendingPos);
            SetStatus($"Teleported to map {pendingMapId} at ({pendingPos.x}, {pendingPos.y}).");
        }
        catch (Exception e)
        {
            SetStatus("Loaded map, manual pos failed: " + e.GetBaseException().Message);
        }
        hasPendingManualPos = false;
    }

    private void EnsureStyles()
    {
        if (stylesReady) return;
        stylesReady = true;

        darkBgTex = MakeTex(new Color(0.10f, 0.11f, 0.14f, 0.94f));
        headerBgTex = MakeTex(new Color(0.18f, 0.22f, 0.30f, 0.98f));
        tabActiveTex = MakeTex(new Color(0.24f, 0.42f, 0.65f, 1.0f));

        boxStyle = new GUIStyle(GUI.skin.box);
        boxStyle.normal.background = darkBgTex;
        boxStyle.padding = new RectOffset(8, 8, 6, 8);

        headerStyle = new GUIStyle(GUI.skin.box);
        headerStyle.normal.background = headerBgTex;
        headerStyle.normal.textColor = Color.white;
        headerStyle.fontStyle = FontStyle.Bold;
        headerStyle.alignment = TextAnchor.MiddleLeft;
        headerStyle.padding = new RectOffset(8, 8, 2, 2);

        tabStyle = new GUIStyle(GUI.skin.button);
        tabStyle.fontStyle = FontStyle.Normal;

        tabActiveStyle = new GUIStyle(GUI.skin.button);
        tabActiveStyle.normal.background = tabActiveTex;
        tabActiveStyle.normal.textColor = Color.white;
        tabActiveStyle.fontStyle = FontStyle.Bold;

        rowLabelStyle = new GUIStyle(GUI.skin.label);
        rowLabelStyle.normal.textColor = new Color(0.92f, 0.94f, 0.97f, 1f);
        rowLabelStyle.alignment = TextAnchor.MiddleLeft;
        rowLabelStyle.wordWrap = false;

        statusStyle = new GUIStyle(GUI.skin.label);
        statusStyle.normal.textColor = new Color(0.75f, 0.92f, 0.78f, 1f);
        statusStyle.fontSize = 11;
        statusStyle.wordWrap = true;
    }

    private static Texture2D MakeTex(Color color)
    {
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        tex.SetPixel(0, 0, color);
        tex.Apply();
        return tex;
    }

    private void OnGUI()
    {
        if (!visible) return;
        try
        {
            EnsureStyles();
            HandleWindowDrag();
            ClampWindowToScreen();

            GUI.Box(windowRect, GUIContent.none, boxStyle);
            GUILayout.BeginArea(new Rect(windowRect.x + 6f, windowRect.y + 4f, windowRect.width - 12f, windowRect.height - 8f));

            DrawHeader();
            GUILayout.Space(4f);
            DrawTabs();
            GUILayout.Space(4f);

            if (activeTab == 0) DrawMapsTab();
            else if (activeTab == 1) DrawItemsTab();
            else if (activeTab == 2) DrawStatsTab();
            else DrawToolsTab();

            GUILayout.FlexibleSpace();
            GUILayout.Label(statusMessage, statusStyle);
            GUILayout.EndArea();
        }
        catch (Exception e)
        {
            DevToolsPlugin.LogSource?.LogWarning("OnGUI error: " + e.GetBaseException().Message);
        }
    }

    private void HandleWindowDrag()
    {
        var ev = Event.current;
        if (ev == null) return;
        var dragRect = new Rect(windowRect.x, windowRect.y, windowRect.width - 36f, HeaderHeight);
        if (ev.type == EventType.MouseDown && ev.button == 0 && dragRect.Contains(ev.mousePosition))
        {
            dragging = true;
            dragOffset = ev.mousePosition - new Vector2(windowRect.x, windowRect.y);
            ev.Use();
        }
        else if (ev.type == EventType.MouseDrag && dragging)
        {
            windowRect.x = ev.mousePosition.x - dragOffset.x;
            windowRect.y = ev.mousePosition.y - dragOffset.y;
            ev.Use();
        }
        else if (ev.type == EventType.MouseUp && dragging)
        {
            dragging = false;
            ev.Use();
        }
    }

    private void ClampWindowToScreen()
    {
        float maxX = Math.Max(0f, Screen.width - windowRect.width);
        float maxY = Math.Max(0f, Screen.height - windowRect.height);
        windowRect.x = Mathf.Clamp(windowRect.x, 0f, maxX);
        windowRect.y = Mathf.Clamp(windowRect.y, 0f, maxY);
    }

    private void DrawHeader()
    {
        int curMap = 0;
        string mapName = "?";
        string posText = "(?, ?)";
        bool isWorld = false;
        try
        {
            if (MapManager.HasInstance)
            {
                curMap = MapManager.Instance.GetCurMapID();
                isWorld = curMap > 0 && MapManager.Instance.IsWorldMapID(curMap);
                mapName = ResolveMapName(curMap, null);
            }
            if (RoamingManager.HasInstance && RoamingManager.Instance.player != null)
            {
                var p = RoamingManager.Instance.player.Pos;
                posText = $"({p.x}, {p.y})";
            }
        }
        catch { }

        GUILayout.BeginHorizontal(headerStyle, GUILayout.Height(HeaderHeight));
        string worldTag = isWorld ? " [WorldMap]" : "";
        string loadTag = "";
        try { if (GameManager.IsLoadingMap) loadTag = " [LOADING]"; } catch { }
        GUILayout.Label($"DevTools | {mapName} (#{curMap}){worldTag}{loadTag} {posText}", rowLabelStyle);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Recover 1400", GUILayout.Width(92f), GUILayout.Height(20f)))
            EmergencyRecoverToLostForest();
        if (GUILayout.Button("X", GUILayout.Width(24f), GUILayout.Height(20f)))
            visible = false;
        GUILayout.EndHorizontal();
    }

    private void DrawTabs()
    {
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Maps (TP)", activeTab == 0 ? tabActiveStyle : tabStyle, GUILayout.Height(24f))) activeTab = 0;
        if (GUILayout.Button("Items", activeTab == 1 ? tabActiveStyle : tabStyle, GUILayout.Height(24f))) activeTab = 1;
        if (GUILayout.Button("Stats / Stamina", activeTab == 2 ? tabActiveStyle : tabStyle, GUILayout.Height(24f))) activeTab = 2;
        if (GUILayout.Button("Tools / Console", activeTab == 3 ? tabActiveStyle : tabStyle, GUILayout.Height(24f))) activeTab = 3;
        GUILayout.EndHorizontal();
    }

    private void DrawMapsTab()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Search:", rowLabelStyle, GUILayout.Width(52f));
        mapSearch = GUILayout.TextField(mapSearch ?? "", GUILayout.Width(210f));
        GUILayout.Label("X:", rowLabelStyle, GUILayout.Width(18f));
        manualX = GUILayout.TextField(manualX ?? "", GUILayout.Width(48f));
        GUILayout.Label("Y:", rowLabelStyle, GUILayout.Width(18f));
        manualY = GUILayout.TextField(manualY ?? "", GUILayout.Width(48f));
        if (GUILayout.Button("Reload", GUILayout.Width(60f)))
        {
            mapCatalogLoaded = false;
            LoadMapCatalog();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Lost Forest (1400)", GUILayout.Height(22f))) TeleportToMap(1400);
        if (int.TryParse((mapSearch ?? "").Trim(), out int directId) && directId >= 1000)
        {
            if (GUILayout.Button($"TP #{directId}", GUILayout.Height(22f))) TeleportToMap(directId);
        }
        GUILayout.EndHorizontal();

        string needle = (mapSearch ?? "").Trim().ToLowerInvariant();
        int shown = 0;
        int totalMatches = 0;

        mapScroll = GUILayout.BeginScrollView(mapScroll, GUILayout.Height(350f));
        for (int i = 0; i < mapCatalog.Count; i++)
        {
            var entry = mapCatalog[i];
            if (needle.Length > 0 && !entry.SearchKey.Contains(needle, StringComparison.Ordinal))
                continue;
            totalMatches++;
            if (shown >= MaxDisplayedRows) continue;
            shown++;

            GUILayout.BeginHorizontal();
            string tag = entry.IsWorldMap ? " [W]" : "";
            GUILayout.Label($"{entry.Id,-6} {entry.Name}{tag}", rowLabelStyle);
            if (GUILayout.Button("TP", GUILayout.Width(44f), GUILayout.Height(20f)))
                TeleportToMap(entry.Id);
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();

        GUILayout.Label($"Showing {shown} / {totalMatches} matches (total {mapCatalog.Count} maps). Leave X/Y blank for default spawn.", statusStyle);
    }

    private void DrawItemsTab()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Search:", rowLabelStyle, GUILayout.Width(52f));
        itemSearch = GUILayout.TextField(itemSearch ?? "", GUILayout.Width(220f));
        GUILayout.Label("Qty:", rowLabelStyle, GUILayout.Width(30f));
        DrawQtyButton(1);
        DrawQtyButton(5);
        DrawQtyButton(10);
        DrawQtyButton(99);
        GUILayout.EndHorizontal();

        string needle = (itemSearch ?? "").Trim().ToLowerInvariant();
        int shown = 0;
        int totalMatches = 0;

        itemScroll = GUILayout.BeginScrollView(itemScroll, GUILayout.Height(375f));
        for (int i = 0; i < itemCatalog.Count; i++)
        {
            var entry = itemCatalog[i];
            if (needle.Length > 0)
            {
                bool match = entry.SearchKey.Contains(needle, StringComparison.Ordinal);
                if (!match && !entry.LocalizedResolved && itemCatalog.Count <= 6000)
                {
                    ResolveItemLocalizedName(entry);
                    match = entry.SearchKey.Contains(needle, StringComparison.Ordinal);
                }
                if (!match) continue;
            }
            totalMatches++;
            if (shown >= MaxDisplayedRows) continue;
            shown++;

            if (!entry.LocalizedResolved) ResolveItemLocalizedName(entry);

            GUILayout.BeginHorizontal();
            GUILayout.Label($"{entry.Id,-7} {entry.DisplayName} [{entry.Category}]", rowLabelStyle);
            if (GUILayout.Button($"Give x{giveQuantity}", GUILayout.Width(76f), GUILayout.Height(20f)))
                GiveItem(entry.Id, giveQuantity, entry.DisplayName);
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();

        GUILayout.Label($"Showing {shown} / {totalMatches} matches (total {itemCatalog.Count} items).", statusStyle);
    }

    private void DrawQtyButton(int q)
    {
        if (GUILayout.Button(q.ToString(), giveQuantity == q ? tabActiveStyle : tabStyle, GUILayout.Width(34f)))
            giveQuantity = q;
    }

    private void DrawStatsTab()
    {
        int curStamina = 0, maxStamina = 100, curMood = 0, maxMood = 100, curLevel = 0;
        GameCharacterInstance mainChar = null;
        try
        {
            if (PlayerTeamManager.HasInstance && PlayerTeamManager.Instance != null)
            {
                var team = PlayerTeamManager.Instance;
                mainChar = team.PlayerDataInstance;
                if (mainChar != null) curLevel = mainChar.Level;
                curStamina = team.GetProp(TeamPropStr.stamina);
                maxStamina = (int)team.GetPropThresholdMax(TeamPropStr.stamina);
                curMood = team.GetProp(TeamPropStr.mood);
                maxMood = (int)team.GetPropThresholdMax(TeamPropStr.mood);
            }
        }
        catch { }

        GUILayout.Label($"Stamina (Выносливость): {curStamina}/{maxStamina}   |   Mood (Настроение): {curMood}/{maxMood}   |   Lv.{curLevel}", rowLabelStyle);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Full Stamina", GUILayout.Height(24f))) RestoreTeamPropToMax(TeamPropStr.stamina, "Stamina");
        if (GUILayout.Button("+25 Stamina", GUILayout.Height(24f))) ModifyTeamProp(TeamPropStr.stamina, 25, "Stamina");
        if (GUILayout.Button("Full Mood", GUILayout.Height(24f))) RestoreTeamPropToMax(TeamPropStr.mood, "Mood");
        if (GUILayout.Button("+1 Lv", GUILayout.Width(54f), GUILayout.Height(24f))) AddCharacterLevel(1);
        if (GUILayout.Button("+10 Lv", GUILayout.Width(58f), GUILayout.Height(24f))) AddCharacterLevel(10);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Delta:", rowLabelStyle, GUILayout.Width(44f));
        DrawStatDeltaButton(1);
        DrawStatDeltaButton(5);
        DrawStatDeltaButton(10);
        DrawStatDeltaButton(50);
        DrawStatDeltaButton(100);
        DrawStatDeltaButton(500);
        DrawStatDeltaButton(-10);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Custom key:", rowLabelStyle, GUILayout.Width(76f));
        customStatKey = GUILayout.TextField(customStatKey ?? "", GUILayout.Width(180f));
        if (GUILayout.Button($"Apply ({(statDelta >= 0 ? "+" : "")}{statDelta})", GUILayout.Width(100f)))
            AddCharacterStat(customStatKey?.Trim(), statDelta, customStatKey?.Trim());
        GUILayout.EndHorizontal();

        statScroll = GUILayout.BeginScrollView(statScroll, GUILayout.Height(285f));
        var defs = GetStatDefinitions();
        string btnLabel = (statDelta >= 0 ? "+" : "") + statDelta;
        for (int i = 0; i < defs.Count; i++)
        {
            var s = defs[i];
            string valText = "?";
            if (mainChar != null)
            {
                try
                {
                    if (s.IsRate)
                    {
                        var bits = Il2CppSystem.Decimal.GetBits(mainChar.GetFinalPropAsDecimal(s.Key, GameCharacterInstance.FinalPropSource.All, true));
                        decimal d = bits != null && bits.Length == 4 ? new decimal(new[] { bits[0], bits[1], bits[2], bits[3] }) : 0m;
                        valText = $"{d * 100m:0.#}%";
                    }
                    else
                    {
                        valText = mainChar.GetFinalProp(s.Key, GameCharacterInstance.FinalPropSource.All, true).ToString();
                    }
                }
                catch { }
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{s.Label,-32} [{s.Key}] = {valText}", rowLabelStyle);
            if (GUILayout.Button(s.IsRate ? btnLabel + "%" : btnLabel, GUILayout.Width(64f), GUILayout.Height(20f)))
                AddCharacterStat(s.Key, statDelta, s.Label, s.IsRate);
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
    }

    private void DrawStatDeltaButton(int d)
    {
        string text = (d >= 0 ? "+" : "") + d;
        if (GUILayout.Button(text, statDelta == d ? tabActiveStyle : tabStyle, GUILayout.Width(46f)))
            statDelta = d;
    }

    private void DrawToolsTab()
    {
        GUILayout.Label("Quick Character / Team Utilities:", rowLabelStyle);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Full HP/EP", GUILayout.Height(28f))) FullHealMainCharacter();
        if (GUILayout.Button("Full Stamina", GUILayout.Height(28f))) RestoreTeamPropToMax(TeamPropStr.stamina, "Stamina");
        if (GUILayout.Button("+1000 EXP", GUILayout.Height(28f))) AddBattleExp(1000);
        if (GUILayout.Button("+10000 Coins", GUILayout.Height(28f))) AddCoins(10000);
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Emergency Recover (Force TP 1400)", GUILayout.Height(28f)))
            EmergencyRecoverToLostForest();
        if (GUILayout.Button("Dump Players/Clones", GUILayout.Width(155f), GUILayout.Height(28f)))
            DumpPlayersAndClones();
        GUILayout.EndHorizontal();

        GUILayout.Space(12f);
        GUILayout.Label("Native Built-in Console (WuLin.ConsoleUI):", rowLabelStyle);
        if (GUILayout.Button("Toggle Native Console (Ctrl+F11)", GUILayout.Height(28f)))
            ToggleNativeConsole();

        GUILayout.Space(8f);
        GUILayout.Label("Run Raw Native Console Command:", rowLabelStyle);
        GUILayout.BeginHorizontal();
        consoleCommand = GUILayout.TextField(consoleCommand ?? "", GUILayout.Height(24f));
        if (GUILayout.Button("Run", GUILayout.Width(64f), GUILayout.Height(24f)))
            RunNativeConsoleCommand(consoleCommand);
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        if (GUILayout.Button("List Native Console Commands (ShowAllCommand)", GUILayout.Height(24f)))
        {
            try
            {
                if (ConsoleUI.Instance != null)
                {
                    ConsoleUI.Instance.Show(false);
                    ConsoleUI.Instance.ShowAllCommand();
                    SetStatus("Opened ConsoleUI and called ShowAllCommand().");
                }
                else
                {
                    SetStatus("ConsoleUI.Instance is null.");
                }
            }
            catch (Exception e)
            {
                SetStatus("ShowAllCommand failed: " + e.GetBaseException().Message);
            }
        }
    }

    private void EnsureCatalogsLoaded()
    {
        if (!mapCatalogLoaded) LoadMapCatalog();
        if (!itemCatalogLoaded) LoadItemCatalog();
    }

    private void LoadMapCatalog()
    {
        mapCatalog.Clear();
        var roamingIds = new SortedSet<int>();
        var npcPathIds = new HashSet<int>();
        var battleOnlyIds = new HashSet<int>();
        var fallbackNames = new Dictionary<int, string>();

        try
        {
            if (MapManager.HasInstance)
            {
                var npcPaths = MapManager.Instance.mapNpcPathData?.data;
                if (npcPaths != null)
                {
                    foreach (var kv in npcPaths)
                    {
                        if (kv.Key >= 1000)
                        {
                            roamingIds.Add(kv.Key);
                            npcPathIds.Add(kv.Key);
                        }
                    }
                }
            }
        }
        catch (Exception e) { DevToolsPlugin.LogSource?.LogWarning("MapManager scan: " + e.GetBaseException().Message); }

        try
        {
            var cab = BaseDataClass.GetGameData<MapIDToCabIconConfigScriptObject>()?.data;
            if (cab != null)
            {
                foreach (var kv in cab)
                {
                    if (kv.Key < 1000) continue;
                    roamingIds.Add(kv.Key);
                    if (kv.Value != null && !string.IsNullOrWhiteSpace(kv.Value.UName))
                        fallbackNames[kv.Key] = kv.Value.UName;
                }
            }
        }
        catch { }

        try
        {
            var factionMaps = BaseDataClass.GetGameData<MapFactionDifficultyDataScriptObject>()?.data;
            if (factionMaps != null)
            {
                foreach (var kv in factionMaps)
                    if (kv.Key >= 1000) roamingIds.Add(kv.Key);
            }
        }
        catch { }

        try
        {
            var battleFields = BaseDataClass.GetGameData<BattleFieldDataScriptObject>()?.data;
            if (battleFields != null)
            {
                foreach (var kv in battleFields)
                    if (kv.Key > 0) battleOnlyIds.Add(kv.Key);
            }
        }
        catch { }

        roamingIds.Add(1400);

        foreach (int id in roamingIds)
        {
            if (!IsPlayableRoamingMapId(id, npcPathIds, battleOnlyIds)) continue;
            fallbackNames.TryGetValue(id, out string fb);
            string resolvedName = ResolveMapNameStrict(id, fb);
            if (string.IsNullOrWhiteSpace(resolvedName)) continue;

            mapCatalog.Add(new MapEntry
            {
                Id = id,
                Name = resolvedName,
                IsWorldMap = false,
                SearchKey = (id + " " + resolvedName).ToLowerInvariant()
            });
        }

        mapCatalogLoaded = mapCatalog.Count > 0;
        SetStatus($"Loaded {mapCatalog.Count} playable roaming maps (World Map & service IDs filtered out).");
    }

    private static bool IsPlayableRoamingMapId(int mapId, HashSet<int> npcPathIds, HashSet<int> battleOnlyIds)
    {
        if (mapId < 1000) return false;
        try
        {
            if (MapManager.HasInstance)
            {
                var mm = MapManager.Instance;
                if (mm.IsWorldMapID(mapId)) return false;
                if (mm.IsCabMapID(mapId)) return false;
            }
        }
        catch { return false; }

        // Exclude pure battle arenas (e.g. 1001) unless they also exist in roaming NPC path data.
        if (battleOnlyIds != null && battleOnlyIds.Contains(mapId) &&
            (npcPathIds == null || !npcPathIds.Contains(mapId)))
            return false;

        return true;
    }

    private static string ResolveMapNameStrict(int mapId, string fallback)
    {
        try
        {
            if (UIWorldMapManager.HasInstance() && UIWorldMapManager.Instance != null)
            {
                string n = UIWorldMapManager.Instance.GetMapName(mapId);
                if (!string.IsNullOrWhiteSpace(n)) return n;
            }
        }
        catch { }
        return !string.IsNullOrWhiteSpace(fallback) ? fallback : (mapId == 1400 ? "Lost Forest" : null);
    }

    private static string ResolveMapName(int mapId, string fallback) =>
        ResolveMapNameStrict(mapId, fallback) ?? ("Map #" + mapId);

    private void LoadItemCatalog()
    {
        itemCatalog.Clear();
        try
        {
            var table = BaseDataClass.GetGameData<ItemDataScriptObject>();
            var arr = table?.ItemData;
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    var d = arr[i];
                    if (d == null || d.Uid <= 0) continue;
                    string raw = string.IsNullOrWhiteSpace(d.UName) ? "Item #" + d.Uid : d.UName;
                    string cat = d.Type.ToString();
                    itemCatalog.Add(new ItemEntry
                    {
                        Id = d.Uid,
                        RawName = raw,
                        DisplayName = raw,
                        Category = cat,
                        SearchKey = (d.Uid + " " + raw + " " + cat).ToLowerInvariant(),
                        LocalizedResolved = false
                    });
                }
                itemCatalog.Sort((a, b) => a.Id.CompareTo(b.Id));
            }
        }
        catch (Exception e)
        {
            DevToolsPlugin.LogSource?.LogWarning("Item catalog load failed: " + e.GetBaseException().Message);
        }

        itemCatalogLoaded = itemCatalog.Count > 0;
        DevToolsPlugin.LogSource?.LogInfo($"DevTools indexed {itemCatalog.Count} items.");
    }

    private static void ResolveItemLocalizedName(ItemEntry entry)
    {
        entry.LocalizedResolved = true;
        try
        {
            var inst = new GameItemInstance(entry.Id, 1, -1);
            if (inst.IsValid && !string.IsNullOrWhiteSpace(inst.ItemName))
            {
                entry.DisplayName = inst.ItemName;
                entry.SearchKey = (entry.Id + " " + entry.DisplayName + " " + entry.RawName + " " + entry.Category).ToLowerInvariant();
            }
        }
        catch { }
    }

    private static void StopPlayerMovementSafely()
    {
        try
        {
            var player = RoamingManager.HasInstance ? RoamingManager.Instance?.player : null;
            if (player != null)
            {
                try { player.InterruptStop(); } catch { }
                try { player.Stop(); } catch { }
                try
                {
                    if (MapManager.HasInstance && player.gameObject != null)
                        MapManager.Instance.StopAutoMove(player.gameObject);
                }
                catch { }
            }
        }
        catch { }
    }

    private static void CleanupBeforeMapLoad()
    {
        StopPlayerMovementSafely();
        try
        {
            if (RoamingManager.HasInstance && RoamingManager.Instance != null)
            {
                try { RoamingManager.Instance.ClearInteractiveTarget(); } catch { }
                try { RoamingManager.Instance.ClearTeleportData(); } catch { }
                // Critical: GameManager.LoadMap -> RoamingManager.CreatePlayer() spawns a new Player GO.
                // Without DestroyPlayerGO() first, every teleport leaves behind a frozen Player clone.
                try { RoamingManager.Instance.DestroyPlayerGO(); } catch { }
            }
        }
        catch { }
        try
        {
            var leftoverPlayers = UnityEngine.Object.FindObjectsOfType<Player>();
            if (leftoverPlayers != null)
            {
                for (int i = 0; i < leftoverPlayers.Length; i++)
                {
                    var p = leftoverPlayers[i];
                    if (p != null && p.gameObject != null)
                    {
                        p.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(p.gameObject);
                    }
                }
            }
        }
        catch { }
    }

    private void DumpPlayersAndClones()
    {
        try
        {
            int playerCount = 0;
            var players = UnityEngine.Object.FindObjectsOfType<Player>();
            if (players != null)
            {
                playerCount = players.Length;
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.gameObject == null) continue;
                    string parent = p.transform.parent != null ? p.transform.parent.name : "<root>";
                    DevToolsPlugin.LogSource?.LogInfo(
                        $"DUMP Player[{i}] name={p.gameObject.name} id={p.gameObject.GetInstanceID()} active={p.gameObject.activeInHierarchy} parent={parent} pos={p.transform.position}");
                }
            }

            int remoteCount = 0;
            var allTr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Transform>());
            if (allTr != null)
            {
                for (int i = 0; i < allTr.Length; i++)
                {
                    var obj = allTr[i];
                    if (obj == null || obj.name != "HeroCoop.RemoteCharacter") continue;
                    var tr = obj.TryCast<Transform>();
                    if (tr == null || tr.gameObject == null || !tr.gameObject.scene.IsValid()) continue;
                    string parent = tr.parent != null ? tr.parent.name : "<root>";
                    DevToolsPlugin.LogSource?.LogInfo(
                        $"DUMP Remote[{remoteCount}] name={tr.gameObject.name} id={tr.gameObject.GetInstanceID()} active={tr.gameObject.activeInHierarchy} parent={parent} pos={tr.position}");
                    remoteCount++;
                }
            }
            SetStatus($"Dump logged: Players={playerCount}, RemoteCharacters={remoteCount} (see LogOutput.log).");
        }
        catch (Exception e)
        {
            SetStatus("Dump failed: " + e.GetBaseException().Message);
        }
    }

    private void TeleportToMap(int mapId)
    {
        try
        {
            if (GameManager.Instance == null) { SetStatus("GameManager.Instance unavailable."); return; }
            if (GameManager.IsLoadingMap) { SetStatus("Map load in progress. Use 'Recover 1400' if stuck."); return; }

            if (!IsPlayableRoamingMapId(mapId, null, null))
            {
                SetStatus($"Blocked unsafe/WorldMap ID #{mapId} (would lock loading screen).");
                return;
            }

            int mx = 0, my = 0;
            bool useManual = int.TryParse((manualX ?? "").Trim(), out mx) &&
                             int.TryParse((manualY ?? "").Trim(), out my);

            if (MapManager.HasInstance && MapManager.Instance.GetCurMapID() == mapId && useManual &&
                RoamingManager.HasInstance && RoamingManager.Instance.player != null)
            {
                StopPlayerMovementSafely();
                RoamingManager.Instance.player.UpdatePos(new Vector3Int(mx, my, 0));
                SetStatus($"Moved on current map {mapId} to ({mx}, {my}).");
                return;
            }

            if (useManual)
            {
                hasPendingManualPos = true;
                pendingMapId = mapId;
                pendingPos = new Vector3Int(mx, my, 0);
                pendingExpireAt = Time.unscaledTime + 12f;
            }
            else
            {
                hasPendingManualPos = false;
            }

            CleanupBeforeMapLoad();
            GameManager.Instance.LoadMap(mapId, false, false);
            SetStatus(useManual
                ? $"Loading map {mapId} -> ({mx}, {my})..."
                : $"Teleporting to map {mapId} (default spawn)...");
        }
        catch (Exception e)
        {
            SetStatus("Teleport failed: " + e.GetBaseException().Message);
            DevToolsPlugin.LogSource?.LogWarning("Teleport failed: " + e);
        }
    }

    private void EmergencyRecoverToLostForest()
    {
        try
        {
            hasPendingManualPos = false;
            CleanupBeforeMapLoad();

            try { GameManager._IsLoadingMap_k__BackingField = false; } catch { }
            try
            {
                if (UILoading.HasInstance() && UILoading.Instance != null)
                    UILoading.Instance.Hide(false);
            }
            catch { }
            try
            {
                if (SystemLoadingManager.HasInstance && SystemLoadingManager.Instance != null)
                    SystemLoadingManager.Instance.HideSystemLoading();
            }
            catch { }
            try
            {
                if (ScreenDarker.HasInstance() && ScreenDarker.Instance != null)
                    ScreenDarker.Instance.Clear();
            }
            catch { }

            if (GameManager.Instance != null)
            {
                GameManager.Instance.LoadMap(1400, false, false);
                SetStatus("Emergency Recover: cleared stuck loading state and forced LoadMap(1400).");
            }
            else
            {
                SetStatus("Emergency Recover: GameManager.Instance is null.");
            }
        }
        catch (Exception e)
        {
            SetStatus("Emergency Recover failed: " + e.GetBaseException().Message);
            DevToolsPlugin.LogSource?.LogWarning("Emergency Recover failed: " + e);
        }
    }

    private void GiveItem(int itemId, int count, string displayName)
    {
        try
        {
            if (!PlayerTeamManager.HasInstance || PlayerTeamManager.Instance == null)
            {
                SetStatus("PlayerTeamManager unavailable.");
                return;
            }
            var pack = new GameItemPack();
            if (!pack.AddItem(itemId, count, false))
            {
                SetStatus($"AddItem failed for {itemId} x{count}.");
                return;
            }
            PlayerTeamManager.Instance.PickupPack(pack, true, false, false, false, false);
            SetStatus($"Granted {displayName} (#{itemId}) x{count}.");
        }
        catch (Exception e)
        {
            SetStatus("GiveItem failed: " + e.GetBaseException().Message);
            DevToolsPlugin.LogSource?.LogWarning("GiveItem failed: " + e);
        }
    }

    private void FullHealMainCharacter()
    {
        try
        {
            var mainChar = PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance?.PlayerDataInstance : null;
            if (mainChar == null) { SetStatus("Main character unavailable."); return; }
            mainChar.FullyRecover(true);
            SetStatus($"Full HP/EP restored ({mainChar.CurHp} HP, {mainChar.CurEp} EP).");
        }
        catch (Exception e)
        {
            SetStatus("Full heal failed: " + e.GetBaseException().Message);
        }
    }

    private void ModifyTeamProp(string propKey, int delta, string label)
    {
        try
        {
            if (!PlayerTeamManager.HasInstance || PlayerTeamManager.Instance == null)
            {
                SetStatus("PlayerTeamManager unavailable.");
                return;
            }
            var team = PlayerTeamManager.Instance;
            team.ModifyProp(propKey, new Il2CppSystem.Decimal(delta), true, false);
            int cur = team.GetProp(propKey);
            SetStatus($"{label} {(delta >= 0 ? "+" : "")}{delta} -> now {cur}.");
        }
        catch (Exception e)
        {
            SetStatus($"{label} modify failed: " + e.GetBaseException().Message);
        }
    }

    private void RestoreTeamPropToMax(string propKey, string label)
    {
        try
        {
            if (!PlayerTeamManager.HasInstance || PlayerTeamManager.Instance == null)
            {
                SetStatus("PlayerTeamManager unavailable.");
                return;
            }
            var team = PlayerTeamManager.Instance;
            int cur = team.GetProp(propKey);
            int max = (int)team.GetPropThresholdMax(propKey);
            if (max <= 0) max = 100;
            int diff = Math.Max(0, max - cur);
            if (diff > 0)
                team.ModifyProp(propKey, new Il2CppSystem.Decimal(diff), true, false);
            SetStatus($"{label} restored to {team.GetProp(propKey)}/{max}.");
        }
        catch (Exception e)
        {
            SetStatus($"{label} restore failed: " + e.GetBaseException().Message);
        }
    }

    private void AddCharacterLevel(int delta)
    {
        try
        {
            var mainChar = PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance?.PlayerDataInstance : null;
            if (mainChar == null) { SetStatus("Main character unavailable."); return; }
            mainChar.ChangeLevelWithLog(delta, true, true);
            mainChar.SetTemporyaryPropDirty();
            mainChar.ComputeTemporyaryProps();
            SetStatus($"Level +{delta} -> now Lv.{mainChar.Level}.");
        }
        catch (Exception e)
        {
            SetStatus("ChangeLevel failed: " + e.GetBaseException().Message);
        }
    }

    private void AddCharacterStat(string statKey, int delta, string label, bool isRate = false)
    {
        if (string.IsNullOrWhiteSpace(statKey)) { SetStatus("Enter a stat key first."); return; }
        try
        {
            var team = PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance : null;
            var mainChar = team?.PlayerDataInstance;
            if (mainChar == null) { SetStatus("Main character unavailable."); return; }
            if (isRate)
            {
                mainChar.ChangeAdditionProp(statKey, new Il2CppSystem.Decimal(delta / 100.0), false, false);
            }
            else
            {
                mainChar.ChangeAdditionPropWithLog(statKey, delta);
            }
            mainChar.SetTemporyaryPropDirty();
            mainChar.ComputeTemporyaryProps();
            try { team.OnPlayerPropChanged(true); } catch { }

            if (isRate)
            {
                var bits = Il2CppSystem.Decimal.GetBits(mainChar.GetFinalPropAsDecimal(statKey, GameCharacterInstance.FinalPropSource.All, true));
                decimal d = bits != null && bits.Length == 4 ? new decimal(new[] { bits[0], bits[1], bits[2], bits[3] }) : 0m;
                SetStatus($"Stat {label} [{statKey}] {(delta >= 0 ? "+" : "")}{delta}% -> now {d * 100m:0.#}%.");
            }
            else
            {
                int after = mainChar.GetFinalProp(statKey, GameCharacterInstance.FinalPropSource.All, true);
                SetStatus($"Stat {label} [{statKey}] {(delta >= 0 ? "+" : "")}{delta} -> now {after}.");
            }
        }
        catch (Exception e)
        {
            SetStatus($"Stat {statKey} failed: " + e.GetBaseException().Message);
        }
    }

    private void AddBattleExp(int amount)
    {
        try
        {
            if (!PlayerTeamManager.HasInstance || PlayerTeamManager.Instance == null)
            {
                SetStatus("PlayerTeamManager unavailable.");
                return;
            }
            PlayerTeamManager.Instance.AddBattleExp(amount, true);
            SetStatus($"Added +{amount} Battle EXP.");
        }
        catch (Exception e)
        {
            SetStatus("AddBattleExp failed: " + e.GetBaseException().Message);
        }
    }

    private void AddCoins(long amount)
    {
        try
        {
            if (!PlayerTeamManager.HasInstance || PlayerTeamManager.Instance == null)
            {
                SetStatus("PlayerTeamManager unavailable.");
                return;
            }
            var pack = new GameItemPack();
            pack.ChangeCurrency((CurrencyType)0, amount, false);
            PlayerTeamManager.Instance.PickupPack(pack, true, false, false, false, false);
            SetStatus($"Added +{amount} Coins.");
        }
        catch (Exception e)
        {
            SetStatus("AddCoins failed: " + e.GetBaseException().Message);
        }
    }

    private void ToggleNativeConsole()
    {
        try
        {
            var ui = ConsoleUI.Instance;
            if (ui == null) { SetStatus("ConsoleUI.Instance unavailable."); return; }
            if (ConsoleUI.IsShowing())
            {
                ui.Hide(false);
                SetStatus("Native ConsoleUI hidden.");
            }
            else
            {
                ui.Show(false);
                SetStatus("Native ConsoleUI opened.");
            }
        }
        catch (Exception e)
        {
            SetStatus("Toggle ConsoleUI failed: " + e.GetBaseException().Message);
        }
    }

    private void RunNativeConsoleCommand(string cmd)
    {
        if (string.IsNullOrWhiteSpace(cmd)) { SetStatus("Enter a console command first."); return; }
        try
        {
            var ui = ConsoleUI.Instance;
            if (ui == null) { SetStatus("ConsoleUI.Instance unavailable."); return; }
            ui.InvokeCommand(cmd.Trim());
            SetStatus("Executed command: " + cmd.Trim());
        }
        catch (Exception e)
        {
            SetStatus("InvokeCommand failed: " + e.GetBaseException().Message);
        }
    }

    private void SetStatus(string msg)
    {
        statusMessage = msg;
        DevToolsPlugin.LogSource?.LogInfo(msg);
    }
}
