using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop;

// Unity thread only. The transport takes a copy of Latest on the same thread.
internal static class BattleProbe
{
    internal static Guid Encounter { get; private set; }
    internal static string Latest { get; private set; } = "";
    internal static Guid CompletedEncounter { get; private set; }
    internal static string CompletedState { get; private set; } = "";
    internal static string CompletedRewards { get; private set; } = "";
    internal static bool Suppressed { get; set; }
    private static Harmony hooks;
    private static ManualLogSource log;
    private static string path, role, outcome;
    private static long nextSample, lastError;
    private static long nextDiscovery;
    private static IntPtr leavingManager;
    private static int lines;
    private static bool fileFault;
    private static int missedEvents;
    private static int roamingMap;
    private static long retryFileAt;
    private static bool capturingRewards;
    private static Guid capEncounter;
    private static int capRmap, capBexp, capLexp;
    private static int? capGuestHp, capGuestEp;
    private static readonly Dictionary<int, int> capItems = new();
    private static readonly Dictionary<int, long> capCurrencies = new();
    private static readonly Dictionary<int, int> midBattleItems = new();
    private static readonly Dictionary<int, long> midBattleCurrencies = new();
    private static int midBattleBexp, midBattleLexp;
    private static readonly List<(int tmpl, int x, int y)> capKills = new();
    private static readonly List<GameCharacterInstance> capKillChars = new();
    private static readonly Dictionary<int, int> capKungfuExp = new();
    private static readonly List<string> capMorals = new();
    private static bool inAddExpForOneCast, sawAddExpInsideCast;
    private static bool inLeaveBattle;
    private static int pickupPackDepth;
    private static int skillAudioDepth;
    private static int castSeq;
    private static int[] lastCast;
    private static int fxSeq;
    private static readonly List<(long Tick, object[] Wire)> fxRing = new();
    private static string lastSfxClip, lastLogLine;
    private static long lastSfxTick, lastLogTick;
    private const int MaxFxRing = 24;
    private const long FxTtlMs = 2500;
    private const long ActiveSampleIntervalMs = 45;
    private const long DiscoveryIntervalMs = 50;
    private static readonly Type Actor = typeof(BattleActor);
    private static readonly Type Manager = typeof(BattleManager);

    internal static void Start(ManualLogSource logger, bool host)
    {
        Stop();
        log = logger;
        role = host ? "Host" : "Join";
        path = Path.Combine(Paths.BepInExRootPath, "coop-diagnostics", "battle100.ndjson");
        fileFault = false;
        missedEvents = 0;
        retryFileAt = 0;
        hooks = new Harmony("local.herosadventure.coop.nativebattle100");
        try
        {
            Hook(typeof(GameManager), "Update", nameof(Pump));
            Hook(Manager, "BattleStart", nameof(Enter), true);
            Hook(Manager, "Update", nameof(Tick));
            Hook(Manager, "BattleComplete", nameof(Complete), true);
            Hook(Manager, "LeaveBattle", nameof(LeavePrefix), true);
            Hook(Manager, "LeaveBattle", nameof(LeavePostfix), false);
            Hook(typeof(PlayerTeamManager), "AddBattleExp", nameof(CaptureBattleExp), true, new[] { typeof(int), typeof(bool) });
            Hook(typeof(PlayerTeamManager), "AddLivingExp", nameof(CaptureLivingExp), true, new[] { typeof(int), typeof(bool) });
            var pickupMethod = AccessTools.DeclaredMethod(typeof(PlayerTeamManager), "PickupPack");
            if (pickupMethod == null) throw new MissingMethodException(typeof(PlayerTeamManager).FullName, "PickupPack");
            hooks.Patch(pickupMethod,
                prefix: new HarmonyMethod(typeof(BattleProbe), nameof(CapturePickupPack)),
                postfix: new HarmonyMethod(typeof(BattleProbe), nameof(EndPickupPack)));
            TryHook(typeof(GameItemPack), "AddItem", nameof(CaptureDirectTeamAddItemById), true, new[] { typeof(int), typeof(int), typeof(bool) });
            TryHook(typeof(GameItemPack), "AddItem", nameof(CaptureDirectTeamAddItemByData), true, new[] { typeof(GameData.ItemData), typeof(int), typeof(bool) });
            TryHook(typeof(PlayerTeamManager), "ApplyMoralPreset", nameof(CaptureMoralPreset), true, new[] { typeof(string), typeof(bool) });
            Hook(typeof(KungfuInstance), "AddExp", nameof(CaptureKungfuAddExp), true, new[] { typeof(int) });
            var castExpMethod = AccessTools.DeclaredMethod(typeof(KungfuInstance), "AddExpForOneCast", new[] { typeof(int).MakeByRefType() });
            if (castExpMethod == null) throw new MissingMethodException(typeof(KungfuInstance).FullName, "AddExpForOneCast");
            hooks.Patch(castExpMethod,
                prefix: new HarmonyMethod(typeof(BattleProbe), nameof(BeginKungfuCastExp)),
                postfix: new HarmonyMethod(typeof(BattleProbe), nameof(EndKungfuCastExp)));
            Hook(Manager, "OnDestroy", nameof(Destroying), true);
            Hook(Manager, "MoveActiveActorTo", nameof(Move), true);
            Hook(Manager, "CastActionForActiveActor", nameof(Cast), true);
            Hook(Actor, "Damage", nameof(Damage));
            Hook(typeof(StoryManager), "StartBattleEvent", nameof(StoryBegin), true);
            Hook(typeof(StoryManager), "OnCommonBattleEnd", nameof(StoryEnd), true);
            // v28: Save-load reset hooks so sticky post-death state never survives reload.
            TryHookAll(typeof(SaveManager), "Load", nameof(OnSaveReload), true);
            TryHookAll(typeof(GameManager), "LoadGame", nameof(OnSaveReload), true);
            // v28: 1:1 native BattleView / EffectManager / ActorView / BattleUI presentation relay hooks.
            TryHook(typeof(BattleView), "CreateBattleTextOnActor", nameof(CaptureBattleText), true);
            TryHook(typeof(BattleView), "CreateInstantKillTextOnActor", nameof(CaptureInstantKillText), true);
            TryHook(typeof(BattleView), "CreateKungfuName", nameof(CaptureKungfuName), true);
            TryHook(typeof(BattleView), "CreateSpKungfuName", nameof(CaptureSpKungfuName), true);
            TryHook(typeof(global::EffectManager), "PlayEffectAtPos", nameof(CapturePlayEffect), true);
            TryHook(typeof(global::EffectManager), "PlaySpecial", nameof(CapturePlaySpecial), true);
            TryHook(typeof(ActorViewElemenetAdapator), "PlayAttackAnimWithCallBack", nameof(CaptureAttackAnim), true);
            TryHook(typeof(ActorViewElemenetAdapator), "HitEffect", nameof(CaptureHitEffect), true);
            TryHook(typeof(ActorViewElemenetAdapator), "DodgeFriendInBattle", nameof(CaptureDodge), true);
            TryHook(typeof(ActorViewElemenetAdapator), "PlaySimpleAnim", nameof(CaptureSimpleAnim), true);
            TryHook(typeof(BattleUI), "FinishAttackPerform", nameof(CaptureKnockout), true);
            // v30: Full combat impact ("juice") hooks: camera shake, camera focus/zoom, screen darken, and battle SFX.
            TryHook(typeof(CameraShaker), "Shake", nameof(CaptureCameraShake), true, new[] { typeof(float), typeof(float) });
            TryHook(typeof(CameraFocuser), "SetFocus", nameof(CaptureCameraFocus), true, new[] { typeof(bool), typeof(float), typeof(float) });
            TryHook(typeof(ScreenDarker), "Show", nameof(CaptureScreenDarkerShow), true);
            TryHook(typeof(ScreenDarker), "Hide", nameof(CaptureScreenDarkerHide), true);
            TryHook(typeof(GlobalAudioManager), "PlaySfx", nameof(CapturePlaySfx), true, new[] { typeof(string), typeof(bool), typeof(bool), typeof(float) });
            // v31: Guard SkillAudioManager.Play / SkillEffect.OnSkillAudio* so prefab skill audio already played
            // by PlayEffectAtPos on Guest is never duplicated as a separate kind=11 PlaySfx event.
            TryHookPair(typeof(global::SkillAudioManager), "Play", nameof(EnterSkillAudio), nameof(ExitSkillAudio));
            TryHookPair(typeof(SkillEffect), "OnSkillAudio1", nameof(EnterSkillAudio), nameof(ExitSkillAudio));
            TryHookPair(typeof(SkillEffect), "OnSkillAudio2", nameof(EnterSkillAudio), nameof(ExitSkillAudio));
            TryHookPair(typeof(SkillEffect), "OnSkillAudio3", nameof(EnterSkillAudio), nameof(ExitSkillAudio));
            // v31: Native bottom-left scrolling combat message log relay (active battle only; LeaveBattle excluded).
            TryHook(typeof(LogDisplayer), "ShowLeftLog", nameof(CaptureLeftLog), true, new[] { typeof(string) });
            Event("observer-ready");
        }
        catch { Stop(); throw; }
    }

    private static void Hook(Type owner, string name, string callback, bool before = false, Type[] parameters = null)
    {
        var target = parameters == null
            ? AccessTools.DeclaredMethod(owner, name)
            : AccessTools.DeclaredMethod(owner, name, parameters);
        if (target == null) throw new MissingMethodException(owner.FullName, name);
        var patch = new HarmonyMethod(typeof(BattleProbe), callback);
        hooks.Patch(target, prefix: before ? patch : null, postfix: before ? null : patch);
    }

    private static void TryHook(Type owner, string name, string callback, bool before = false, Type[] parameters = null)
    {
        try
        {
            var target = parameters == null
                ? AccessTools.DeclaredMethod(owner, name)
                : AccessTools.DeclaredMethod(owner, name, parameters);
            if (target == null) return;
            var patch = new HarmonyMethod(typeof(BattleProbe), callback);
            hooks.Patch(target, prefix: before ? patch : null, postfix: before ? null : patch);
        }
        catch (Exception ex)
        {
            log?.LogWarning($"BattleProbe optional hook {owner?.Name}.{name} skipped: {ex.Message}");
        }
    }

    private static void TryHookPair(Type owner, string name, string prefixCb, string postfixCb)
    {
        try
        {
            var target = AccessTools.DeclaredMethod(owner, name);
            if (target == null) return;
            hooks.Patch(target,
                prefix: new HarmonyMethod(typeof(BattleProbe), prefixCb),
                postfix: new HarmonyMethod(typeof(BattleProbe), postfixCb));
        }
        catch (Exception ex)
        {
            log?.LogWarning($"BattleProbe optional hook-pair {owner?.Name}.{name} skipped: {ex.Message}");
        }
    }

    private static void TryHookAll(Type owner, string name, string callback, bool before = false)
    {
        try
        {
            var patch = new HarmonyMethod(typeof(BattleProbe), callback);
            foreach (var m in AccessTools.GetDeclaredMethods(owner))
            {
                if (m.Name != name) continue;
                hooks.Patch(m, prefix: before ? patch : null, postfix: before ? null : patch);
            }
        }
        catch (Exception ex)
        {
            log?.LogWarning($"BattleProbe optional hook-all {owner?.Name}.{name} skipped: {ex.Message}");
        }
    }

    private static void OnSaveReload()
    {
        try
        {
            BattleManager.battleFinishResult = BattleFinishResult.Win;
            BattleManager.playerIsRetreated = false;
            ResetCapture();
            ResetBattleKungfuCapture();
            leavingManager = IntPtr.Zero;
            Encounter = Guid.Empty;
            CompletedEncounter = Guid.Empty;
            CompletedState = "";
            CompletedRewards = "";
            Latest = "";
            outcome = null;
        }
        catch { }
    }

    internal static void RequestImmediateSample()
    {
        nextSample = 0;
        nextDiscovery = 0;
    }

    private static void Pump()
    {
        // Instant duels can already be accepting stock player input without hitting the
        // BattleStart wrapper. Probe the current real roster from the game loop as well.
        if (!Suppressed)
        {
            try
            {
                // v37: Latch any standard ROAMING map while roaming; World Map (IsWorldMapID) latches 0 (fail-closed).
                if (RoamingManager.HasInstance && RoamingManager.IsRoamingMode && MapManager.HasInstance && !GameManager.IsLoadingMap)
                {
                    int curMap = MapManager.Instance.GetCurMapID();
                    bool isWorld = curMap > 0 && MapManager.Instance.IsWorldMapID(curMap);
                    roamingMap = CoopMapPolicy.IsStandardRoamingMap(curMap, isWorld) ? curMap : 0;
                }
                long now = Environment.TickCount64;
                if (now >= nextDiscovery)
                {
                    nextDiscovery = now + DiscoveryIntervalMs;
                    var manager = BattleManager.instance;
                    if (!manager && BattleManager.HasInstance) manager = BattleManager.Instance;
                    if (!manager || RoamingManager.IsRoamingMode)
                    {
                        if (Encounter != Guid.Empty) LeaveFallback();
                        leavingManager = IntPtr.Zero;
                    }
                    else if (Encounter != Guid.Empty)
                        Tick(manager);
                    else if (leavingManager != manager.Pointer && !manager.isBattleFinished)
                    {
                        var current = manager.ActorInAction;
                        if (current?.info?.characterInstance != null && current.IsInBattle)
                        {
                            Enter();
                            Event("attach-active-turn", Id(current));
                            Tick(manager);
                        }
                    }
                }
            }
            catch (Exception ex) { Fault(ex); }
        }
        BattleRuntime.Tick();
    }

    private static void Enter()
    {
        if (Suppressed) return;
        if (Encounter != Guid.Empty && outcome == null) return;
        leavingManager = IntPtr.Zero;
        Encounter = Guid.NewGuid();
        CompletedEncounter = Guid.Empty;
        CompletedState = "";
        CompletedRewards = "";
        Latest = "";
        outcome = null;
        ResetCapture();
        ResetBattleKungfuCapture();
        nextSample = lastError = lines = 0;
        Event("battle-start");
    }

    private static int? Id(BattleActor actor) => actor?.info?.characterInstance?.InstanceId;

    private static void Tick(BattleManager __instance)
    {
        if (Suppressed) return;
        long now = Environment.TickCount64;
        if (Encounter == Guid.Empty || now < nextSample) return;
        nextSample = now + ActiveSampleIntervalMs;
        try
        {
            Capture(__instance);
            if (outcome != null && Latest.Length > 0)
            {
                CompletedEncounter = Encounter;
                CompletedState = Latest;
            }
        }
        catch (Exception ex) { Fault(ex); }
    }

    private static void Capture(BattleManager manager)
    {
        var raw = manager.GetAllBattleActors(true);
        if (raw == null || raw.Count == 0) { Latest = ""; return; }
        var roster = new List<BattleActor>();
        int inBattleCount = 0;
        var teamCounts = new int[4];
        var sampleTemplates = new List<int>();
        for (int i = 0; i < raw.Count; i++)
        {
            var a = raw[i];
            if (a?.info?.characterInstance == null) continue;
            int team = (int)a.battleTeam;
            if ((uint)team < 4) teamCounts[team]++;
            if (a.IsInBattle) inBattleCount++;
            if (WildEncounter.IsCombatParticipant(team, a.IsInBattle, a.IsDeadOnBattle))
            {
                roster.Add(a);
                if (sampleTemplates.Count < 8) sampleTemplates.Add(a.info.characterInstance.TempleteUid);
            }
        }
        if (roster.Count == 0) { Latest = ""; return; }
        if (roster.Count > 12)
        {
            log?.LogWarning($"BATTLE100 ROSTER OVERFLOW total={raw.Count} filtered={roster.Count} inBattle={inBattleCount} teams=P:{teamCounts[0]}/E:{teamCounts[1]}/A:{teamCounts[2]}/N:{teamCounts[3]} templates={string.Join(",", sampleTemplates)}");
            throw new InvalidDataException("Combat snapshot exceeds twelve-actor pilot limit");
        }
        var actors = new List<int[]>();
        for (int i = 0; i < roster.Count; i++)
        {
            var actor = roster[i];
            var character = actor.info.characterInstance;
            var props = actor.battleActorProp;
            int Prop(BattleActor.BattleActorPropTypes key) => props.GetProp(key);
            var pos = actor.actorPositionInt;
            actors.Add(new [] {
                character.InstanceId, character.TempleteUid, (int)actor.battleTeam, actor.isAI ? 1 : 0,
                pos.x, pos.y, Prop(BattleActor.BattleActorPropTypes.Hp), Prop(BattleActor.BattleActorPropTypes.HpMax),
                Prop(BattleActor.BattleActorPropTypes.Ep), Prop(BattleActor.BattleActorPropTypes.EpMax),
                Prop(BattleActor.BattleActorPropTypes.NegPoison), Prop(BattleActor.BattleActorPropTypes.NegInjure),
                Prop(BattleActor.BattleActorPropTypes.NegSeal), Prop(BattleActor.BattleActorPropTypes.NegBleed),
                Prop(BattleActor.BattleActorPropTypes.NegBlind), actor.IsAlive ? 1 : 0 });
        }
        var control = BattleControl.instance;
        var fxPayload = SnapshotFxForWire();
        string BuildSnapshot(List<object[]> fxList) => JsonSerializer.Serialize(new { v = 1, map = manager.battleMapId, rmap = roamingMap, mode = (int)BattleManager.curBattleMode,
            friendly = BattleManager.isFriendlyDuel,
            story = BattleManager.isStoryBattle, turn = Id(manager.ActorInAction), control = control ? (int?)control.actorControlState : null,
            outcome, cast = lastCast, fx = fxList != null && fxList.Count > 0 ? fxList : null, actors });

        string json = BuildSnapshot(fxPayload);
        while (fxPayload != null && fxPayload.Count > 0 && Encoding.UTF8.GetByteCount(json) > 1960)
        {
            fxPayload.RemoveAt(0);
            json = BuildSnapshot(fxPayload);
        }
        if (Encoding.UTF8.GetByteCount(json) > 2000) throw new InvalidDataException("Combat snapshot exceeds wire limit");
        if (json != Latest) { Latest = json; Event("state", json); }
    }

    private static void Complete(BattleManager __instance, BattleFinishResult __0)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        outcome = __0.ToString();
        Event("battle-complete", outcome);
        try
        {
            CaptureGuestVitals(__instance);
            Capture(__instance);
            if (Latest.Length > 0)
            {
                CompletedEncounter = Encounter;
                CompletedState = Latest;
            }
        }
        catch (Exception ex) { Fault(ex); }
    }

    private static void CaptureGuestVitals(BattleManager manager)
    {
        if (!manager) return;
        try
        {
            static bool TryReadActor(BattleActor a)
            {
                if (a?.info?.characterInstance == null || a.info.characterInstance.InstanceId != -1 || a.battleActorProp == null)
                    return false;
                capGuestHp = Math.Max(0, a.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp));
                capGuestEp = Math.Max(0, a.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep));
                return true;
            }
            var raw = manager.GetAllBattleActors(true);
            if (raw != null)
                for (int i = 0; i < raw.Count; i++)
                    if (TryReadActor(raw[i])) return;
            var dead = manager.deadActors;
            if (dead != null)
                for (int i = 0; i < dead.Count; i++)
                    if (TryReadActor(dead[i])) return;
        }
        catch { }
    }

    private static void ResetCapture()
    {
        capturingRewards = false;
        capEncounter = Guid.Empty;
        capRmap = capBexp = capLexp = 0;
        capGuestHp = capGuestEp = null;
        capItems.Clear();
        capCurrencies.Clear();
        capKills.Clear();
        capKillChars.Clear();
    }

    private static void ResetBattleKungfuCapture()
    {
        capKungfuExp.Clear();
        capMorals.Clear();
        midBattleItems.Clear();
        midBattleCurrencies.Clear();
        midBattleBexp = 0;
        midBattleLexp = 0;
        inAddExpForOneCast = false;
        sawAddExpInsideCast = false;
        inLeaveBattle = false;
        skillAudioDepth = 0;
        castSeq = 0;
        lastCast = null;
        fxSeq = 0;
        fxRing.Clear();
        lastSfxClip = null;
        lastSfxTick = 0;
        lastLogLine = null;
        lastLogTick = 0;
    }

    private static void BeginKungfuCastExp()
    {
        inAddExpForOneCast = true;
        sawAddExpInsideCast = false;
    }

    private static void EndKungfuCastExp(KungfuInstance __instance, int __0)
    {
        bool alreadyRecorded = sawAddExpInsideCast;
        inAddExpForOneCast = false;
        sawAddExpInsideCast = false;
        if (!alreadyRecorded && __0 > 0)
            RecordGuestKungfuExp(__instance, __0);
    }

    private static void CaptureKungfuAddExp(KungfuInstance __instance, int __0)
    {
        if (inAddExpForOneCast) sawAddExpInsideCast = true;
        if (__0 > 0)
            RecordGuestKungfuExp(__instance, __0);
    }

    private static void RecordGuestKungfuExp(KungfuInstance kf, int amount)
    {
        if (Suppressed || Encounter == Guid.Empty || kf == null || amount <= 0) return;
        if (!CoopMapPolicy.IsCoopBattleAllowed(roamingMap, false, BattleManager.isStoryBattle, (int)BattleManager.curBattleMode))
            return;
        try
        {
            var owner = kf.GameCharacterInstance;
            if (owner == null || owner.InstanceId != -1) return;
            int kfId = kf.TempleteUid;
            if (kfId <= 0) return;
            if (capKungfuExp.Count >= 32 && !capKungfuExp.ContainsKey(kfId)) return;
            capKungfuExp[kfId] = capKungfuExp.TryGetValue(kfId, out int cur) ? cur + amount : amount;
        }
        catch { }
    }

    private static bool IsSafeLootItemId(int itemId, int count)
    {
        if (itemId <= 0 || count <= 0) return false;
        try
        {
            var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(itemId);
            if (data == null) return false;
            return CoopRewardItemPolicy.IsAllowedLootItem(itemId, (long)data.Type, count, data.Price);
        }
        catch { return false; }
    }

    private static void BeginRewardCapture(BattleManager manager)
    {
        var seen = new HashSet<int>();
        bool sawEnemy = false;
        bool allEnemiesEligible = true;
        void InspectActor(BattleActor actor)
        {
            if (actor?.info?.characterInstance == null) return;
            if (actor.battleTeam != BattleTeamEnum.Enemy) return;
            if (!WildEncounter.IsCombatParticipant((int)actor.battleTeam, actor.IsInBattle, actor.IsDeadOnBattle)) return;
            var c = actor.info.characterInstance;
            if (!seen.Add(c.InstanceId)) return;
            sawEnemy = true;
            var t = c.Templete;
            if (c.IsMainCharacter || t == null ||
                WildEncounter.NativeReason(c.TempleteUid, t.NpcType.ToString(), t.IsUnique, t.HasBossIndicator, t.SurviveInInstantBattle) != null)
            {
                allEnemiesEligible = false;
                return;
            }
            // Stage 4 fail-closed world isolation: only emit mob despawn kill entries for auto-respawning generic mobs.
            if ((!actor.IsAlive || actor.IsDeadOnBattle) && c.CouldAutoRespawn)
            {
                var pos = c.CurPos != Vector3Int.zero ? c.CurPos : actor.actorPositionInt;
                capKills.Add((c.TempleteUid, pos.x, pos.y));
                capKillChars.Add(c);
            }
        }
        var raw = manager.GetAllBattleActors(true);
        if (raw != null)
            for (int i = 0; i < raw.Count; i++) InspectActor(raw[i]);
        var dead = manager.deadActors;
        if (dead != null)
            for (int i = 0; i < dead.Count; i++) InspectActor(dead[i]);
        if (!sawEnemy || !allEnemiesEligible) return;
        capturingRewards = true;
        capEncounter = Encounter;
        capRmap = roamingMap;
    }

    private static bool IsActiveWildLostForestBattle() =>
        !Suppressed && Encounter != Guid.Empty &&
        CoopMapPolicy.IsCoopBattleAllowed(roamingMap, false, BattleManager.isStoryBattle, (int)BattleManager.curBattleMode);

    private static void CaptureBattleExp(int __0)
    {
        if (Suppressed || __0 <= 0) return;
        if (capturingRewards) capBexp += __0;
        else if (IsActiveWildLostForestBattle() && !inLeaveBattle) midBattleBexp += __0;
    }

    private static void CaptureLivingExp(int __0)
    {
        if (Suppressed || __0 <= 0) return;
        if (capturingRewards) capLexp += __0;
        else if (IsActiveWildLostForestBattle() && !inLeaveBattle) midBattleLexp += __0;
    }

    private static void CaptureMoralPreset(string __0, bool __1)
    {
        if (Suppressed || Encounter == Guid.Empty || string.IsNullOrWhiteSpace(__0)) return;
        if (!CoopMapPolicy.IsCoopBattleAllowed(roamingMap, false, BattleManager.isStoryBattle, (int)BattleManager.curBattleMode))
            return;
        if (capMorals.Count >= 8) return;
        string key = TrimFxText(__0, 48);
        if (key.Length > 0)
            capMorals.Add(key);
    }

    private static void RecordPackInto(GameItemPack pack, Dictionary<int, int> itemsDest, Dictionary<int, long> currenciesDest)
    {
        var contents = pack.Contents;
        if (contents != null)
        {
            for (int i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (item == null || !item.IsValid || item.TempleteId <= 0 || item.Stack <= 0) continue;
                var data = item.Templete;
                if (data == null || !CoopRewardItemPolicy.IsAllowedLootItem(item.TempleteId, (long)data.Type, item.Stack, data.Price, item.IsForbidden))
                    continue;
                itemsDest[item.TempleteId] = itemsDest.TryGetValue(item.TempleteId, out int cur) ? cur + item.Stack : item.Stack;
            }
        }
        var currencies = pack.Currencies;
        if (currencies != null)
        {
            foreach (var kv in currencies)
            {
                if (kv.Value <= 0) continue;
                int key = (int)kv.Key;
                currenciesDest[key] = currenciesDest.TryGetValue(key, out long cur) ? cur + kv.Value : kv.Value;
            }
        }
    }

    private static void CapturePickupPack(GameItemPack __0)
    {
        pickupPackDepth++;
        if (Suppressed || __0 == null || pickupPackDepth > 1) return;
        try
        {
            if (capturingRewards)
                RecordPackInto(__0, capItems, capCurrencies);
            else if (IsActiveWildLostForestBattle() && !inLeaveBattle)
                RecordPackInto(__0, midBattleItems, midBattleCurrencies);
        }
        catch (Exception e) { log?.LogWarning("Battle observer reward pack capture failed safely: " + e.Message); }
    }

    private static void EndPickupPack()
    {
        if (pickupPackDepth > 0) pickupPackDepth--;
    }

    private static void CaptureDirectTeamAddItemById(GameItemPack __instance, int __0, int __1)
    {
        if (pickupPackDepth > 0 || Suppressed || __instance == null || __0 <= 0 || __1 <= 0) return;
        try
        {
            var teamBag = PlayerTeamManager.HasInstance ? PlayerTeamManager.Instance?.TeamInventory : null;
            if (teamBag == null || __instance.Pointer != teamBag.Pointer) return;
            if (!IsSafeLootItemId(__0, __1)) return;
            if (capturingRewards)
                capItems[__0] = capItems.TryGetValue(__0, out int cur) ? cur + __1 : __1;
            else if (IsActiveWildLostForestBattle() && !inLeaveBattle)
                midBattleItems[__0] = midBattleItems.TryGetValue(__0, out int cur) ? cur + __1 : __1;
        }
        catch { }
    }

    private static void CaptureDirectTeamAddItemByData(GameItemPack __instance, GameData.ItemData __0, int __1)
    {
        if (pickupPackDepth > 0 || Suppressed || __instance == null || __0 == null || __0.Uid <= 0 || __1 <= 0) return;
        CaptureDirectTeamAddItemById(__instance, __0.Uid, __1);
    }

    private static void LeavePrefix(BattleManager __instance)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        inLeaveBattle = true;
        int? prevGhp = capGuestHp, prevGep = capGuestEp;
        ResetCapture();
        capGuestHp = prevGhp;
        capGuestEp = prevGep;
        try
        {
            var manager = __instance ?? BattleManager.instance;
            if (manager)
            {
                leavingManager = manager.Pointer;
                CaptureGuestVitals(manager);
            }
            Event("battle-leave", outcome);
            if (manager && outcome == "Win" &&
                CoopMapPolicy.IsCoopBattleAllowed(roamingMap, false, BattleManager.isStoryBattle, (int)BattleManager.curBattleMode))
            {
                BeginRewardCapture(manager);
            }
        }
        catch (Exception e) { log?.LogWarning("Battle observer leave prefix failed safely: " + e); }
    }

    private static void LeavePostfix()
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            if (capturingRewards && capEncounter == Encounter)
            {
                // v34: Merge mid-battle Class A mob drops/EXP captured prior to LeaveBattle (e.g., OnBattleActorDead -> PickupPack).
                capBexp += midBattleBexp;
                capLexp += midBattleLexp;
                foreach (var kv in midBattleItems)
                    capItems[kv.Key] = capItems.TryGetValue(kv.Key, out int cur) ? cur + kv.Value : kv.Value;
                foreach (var kv in midBattleCurrencies)
                    capCurrencies[kv.Key] = capCurrencies.TryGetValue(kv.Key, out long cur) ? cur + kv.Value : kv.Value;

                var itemsArr = new List<int[]>(capItems.Count);
                foreach (var kv in capItems) itemsArr.Add(new[] { kv.Key, kv.Value });
                var curArr = new List<long[]>(capCurrencies.Count);
                foreach (var kv in capCurrencies) curArr.Add(new[] { (long)kv.Key, kv.Value });
                var killsArr = new List<int[]>(capKills.Count);
                for (int i = 0; i < capKills.Count; i++)
                    killsArr.Add(new[] { capKills[i].tmpl, capKills[i].x, capKills[i].y });
                var kexpArr = new List<int[]>(capKungfuExp.Count);
                foreach (var kv in capKungfuExp)
                    if (kv.Key > 0 && kv.Value > 0) kexpArr.Add(new[] { kv.Key, kv.Value });
                CompletedEncounter = capEncounter;
                var rewardObj = new Dictionary<string, object>(11)
                {
                    ["e"] = capEncounter.ToString("N"),
                    ["rmap"] = capRmap,
                    ["bexp"] = capBexp,
                    ["lexp"] = capLexp,
                    ["items"] = itemsArr,
                    ["cur"] = curArr,
                    ["kills"] = killsArr,
                    ["kexp"] = kexpArr
                };
                if (capMorals.Count > 0)
                    rewardObj["morals"] = new List<string>(capMorals);
                if (capGuestHp.HasValue && capGuestEp.HasValue)
                {
                    rewardObj["ghp"] = capGuestHp.Value;
                    rewardObj["gep"] = capGuestEp.Value;
                }
                CompletedRewards = JsonSerializer.Serialize(rewardObj);
                log?.LogInfo($"REWARD CAPTURE encounter={capEncounter:N} kills={killsArr.Count} bexp={capBexp} lexp={capLexp} kexp={kexpArr.Count} items={itemsArr.Count} morals={capMorals.Count} ghp={(capGuestHp?.ToString() ?? "none")} gep={(capGuestEp?.ToString() ?? "none")}");
                for (int i = 0; i < capKillChars.Count; i++)
                {
                    try
                    {
                        var kc = capKillChars[i];
                        if (kc == null) continue;
                        log?.LogInfo($"MOB POST-LEAVE encounter={capEncounter:N} id={kc.InstanceId} tmpl={kc.TempleteUid} alive={kc.IsAlive} autoRespawn={kc.CouldAutoRespawn} respawnDur={kc.RespawnDurationByQuarter} respawnTime={kc.respawnTime}");
                    }
                    catch { }
                }
            }
        }
        catch (Exception e) { log?.LogWarning("Battle observer leave postfix failed safely: " + e); }
        finally
        {
            ResetCapture();
            ResetBattleKungfuCapture();
            Encounter = Guid.Empty;
            Latest = "";
            outcome = null;
        }
    }

    private static void LeaveFallback()
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            var manager = BattleManager.instance;
            if (manager) leavingManager = manager.Pointer;
            Event("battle-leave", outcome);
        }
        catch(Exception e) { log?.LogWarning("Battle observer leave cleanup failed safely: "+e); }
        finally { ResetCapture(); ResetBattleKungfuCapture(); Encounter=Guid.Empty; Latest=""; outcome=null; }
    }

    // OnDestroy runs while Unity's singleton wrapper may already be invalid or during app shutdown.
    // Never dereference __instance or throw from this teardown prefix.
    private static void Destroying(BattleManager __instance)
    {
        try
        {
            if (Suppressed || Encounter == Guid.Empty) return;
            try { Event("battle-manager-destroy-observer", outcome); }
            catch (Exception e) { try { log?.LogWarning("Battle observer OnDestroy callback failed safely: " + e.Message); } catch { } }
        }
        catch { }
        finally
        {
            try { ResetCapture(); } catch { }
            try { ResetBattleKungfuCapture(); } catch { }
            leavingManager = IntPtr.Zero;
            Encounter = Guid.Empty;
            Latest = "";
            outcome = null;
        }
    }

    private static void Move(BattleManager __instance, Vector3Int __0)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            Event("move", new { actor = Id(__instance.ActorInAction), x = __0.x, y = __0.y });
            nextSample = 0;
            nextDiscovery = 0;
        }
        catch (Exception ex) { Fault(ex); }
    }

    private static void Cast(BattleManager __instance, KungfuActionCastData __0)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            var actorId = Id(__instance.ActorInAction);
            Event("cast", new { actor = actorId });
            if (__0 != null && __0.kungfuInstance != null && actorId.HasValue)
            {
                int skillId = __0.kungfuInstance.TempleteUid;
                if (skillId > 0)
                {
                    castSeq++;
                    lastCast = new[] { castSeq, actorId.Value, skillId, __0.pos.x, __0.pos.y };
                    nextSample = 0;
                    nextDiscovery = 0;
                }
            }
        }
        catch (Exception ex) { Fault(ex); }
    }

    private static int PackColor(Color c)
    {
        int r = Math.Clamp((int)Math.Round(c.r * 255f), 0, 255);
        int g = Math.Clamp((int)Math.Round(c.g * 255f), 0, 255);
        int b = Math.Clamp((int)Math.Round(c.b * 255f), 0, 255);
        int a = Math.Clamp((int)Math.Round(c.a * 255f), 0, 255);
        return (r << 24) | (g << 16) | (b << 8) | a;
    }

    private static string TrimFxText(string text, int maxLen = 48)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string cleaned = text.Replace("\r", "").Replace("\n", " ").Trim();
        return cleaned.Length <= maxLen ? cleaned : cleaned.Substring(0, maxLen);
    }

    private static void PushFx(object[] wireRow)
    {
        long now = Environment.TickCount64;
        while (fxRing.Count >= MaxFxRing) fxRing.RemoveAt(0);
        fxRing.Add((now, wireRow));
        nextSample = 0;
        nextDiscovery = 0;
    }

    private static List<object[]> SnapshotFxForWire()
    {
        if (fxRing.Count == 0) return null;
        long now = Environment.TickCount64;
        for (int i = fxRing.Count - 1; i >= 0; i--)
            if (now - fxRing[i].Tick > FxTtlMs) fxRing.RemoveAt(i);
        if (fxRing.Count == 0) return null;
        var list = new List<object[]>(fxRing.Count);
        for (int i = 0; i < fxRing.Count; i++) list.Add(fxRing[i].Wire);
        return list;
    }

    private static void CaptureBattleText(BattleActor __0, float __1, string __2, Color __3, float __4, float __5, bool __6)
    {
        if (Suppressed || Encounter == Guid.Empty || __0 == null || string.IsNullOrEmpty(__2)) return;
        try
        {
            var id = Id(__0);
            if (!id.HasValue) return;
            string txt = TrimFxText(__2, 48);
            if (txt.Length == 0) return;
            int sizeX100 = Math.Clamp((int)Math.Round(__4 * 100f), 50, 250);
            int offBucket = Math.Clamp((int)Math.Round(__1 * 20f), 0, 60);
            int flags = (__6 ? 1 : 0) | (offBucket << 2);
            PushFx(new object[] { ++fxSeq, 1, id.Value, txt, PackColor(__3), sizeX100, flags });
        }
        catch { }
    }

    private static void CaptureInstantKillText(BattleActor __0, float __1, float __2)
    {
        if (Suppressed || Encounter == Guid.Empty || __0 == null) return;
        try
        {
            var id = Id(__0);
            if (!id.HasValue) return;
            int offBucket = Math.Clamp((int)Math.Round(__1 * 20f), 0, 60);
            PushFx(new object[] { ++fxSeq, 1, id.Value, "KO", PackColor(Color.red), 130, 2 | (offBucket << 2) });
        }
        catch { }
    }

    private static void CaptureKungfuName(ViewElemenetAdapator __0, string __1, Color __2, string __3, float __4)
    {
        if (Suppressed || Encounter == Guid.Empty || __0 == null || string.IsNullOrEmpty(__1)) return;
        try
        {
            var actorView = __0.TryCast<ActorViewElemenetAdapator>();
            var id = Id(actorView?.cachedActor);
            if (!id.HasValue) return;
            PushFx(new object[] { ++fxSeq, 2, id.Value, TrimFxText(__1, 40), PackColor(__2), TrimFxText(__3, 32), 0 });
        }
        catch { }
    }

    private static void CaptureSpKungfuName(ViewElemenetAdapator __0, string __1, float __2)
    {
        if (Suppressed || Encounter == Guid.Empty || __0 == null || string.IsNullOrEmpty(__1)) return;
        try
        {
            var actorView = __0.TryCast<ActorViewElemenetAdapator>();
            var id = Id(actorView?.cachedActor);
            if (!id.HasValue) return;
            PushFx(new object[] { ++fxSeq, 2, id.Value, TrimFxText(__1, 40), PackColor(Color.white), "", 1 });
        }
        catch { }
    }

    private static void CapturePlayEffect(string __0, Vector3Int __1, Il2CppSystem.Action __2, bool __3, TileDirection __4)
    {
        if (Suppressed || Encounter == Guid.Empty || string.IsNullOrEmpty(__0)) return;
        try
        {
            PushFx(new object[] { ++fxSeq, 3, TrimFxText(__0, 48), __1.x, __1.y, (int)__4, __3 ? 1 : 0 });
        }
        catch { }
    }

    private static void CaptureAttackAnim(ActorViewElemenetAdapator __instance, string __0)
    {
        if (Suppressed || Encounter == Guid.Empty || __instance == null || string.IsNullOrEmpty(__0)) return;
        try
        {
            var actor = __instance.cachedActor;
            var id = Id(actor);
            if (!id.HasValue) return;
            PushFx(new object[] { ++fxSeq, 4, id.Value, TrimFxText(__0, 32), (int)actor.actorDir });
        }
        catch { }
    }

    private static void CaptureHitEffect(ActorViewElemenetAdapator __instance)
    {
        if (Suppressed || Encounter == Guid.Empty || __instance == null) return;
        try
        {
            var id = Id(__instance.cachedActor);
            if (!id.HasValue) return;
            PushFx(new object[] { ++fxSeq, 5, id.Value });
        }
        catch { }
    }

    private static void CaptureDodge(ActorViewElemenetAdapator __instance, TileDirection __0)
    {
        if (Suppressed || Encounter == Guid.Empty || __instance == null) return;
        try
        {
            var id = Id(__instance.cachedActor);
            if (!id.HasValue) return;
            PushFx(new object[] { ++fxSeq, 6, id.Value, (int)__0 });
        }
        catch { }
    }

    private static void CaptureKnockout()
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            PushFx(new object[] { ++fxSeq, 7 });
        }
        catch { }
    }

    private static void CaptureCameraShake(float __0, float __1)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            int durMs = Math.Clamp((int)Math.Round(__0 * 1000f), 20, 3000);
            int strX100 = Math.Clamp((int)Math.Round(__1 * 100f), 1, 5000);
            PushFx(new object[] { ++fxSeq, 8, durMs, strX100 });
        }
        catch { }
    }

    private static void CaptureCameraFocus(bool __0, float __1, float __2)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            int sizeX100 = Math.Clamp((int)Math.Round(__1 * 100f), 0, 5000);
            int speedX100 = Math.Clamp((int)Math.Round(__2 * 100f), 0, 5000);
            PushFx(new object[] { ++fxSeq, 9, __0 ? 1 : 0, sizeX100, speedX100 });
        }
        catch { }
    }

    private static void CaptureScreenDarkerShow(float __0)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            int useTimeMs = Math.Clamp((int)Math.Round(__0 * 1000f), 0, 3000);
            PushFx(new object[] { ++fxSeq, 10, 1, useTimeMs });
        }
        catch { }
    }

    private static void CaptureScreenDarkerHide(float __0)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            int useTimeMs = Math.Clamp((int)Math.Round(__0 * 1000f), 0, 3000);
            PushFx(new object[] { ++fxSeq, 10, 0, useTimeMs });
        }
        catch { }
    }

    private static void EnterSkillAudio() => skillAudioDepth++;
    private static void ExitSkillAudio() { if (skillAudioDepth > 0) skillAudioDepth--; }

    private static bool IsSuppressedSfx(string clip)
    {
        if (string.IsNullOrEmpty(clip)) return true;
        return clip.StartsWith("UI_", StringComparison.OrdinalIgnoreCase) ||
               clip.StartsWith("Button", StringComparison.OrdinalIgnoreCase) ||
               clip.StartsWith("Click", StringComparison.OrdinalIgnoreCase) ||
               clip.StartsWith("Effect/skill", StringComparison.OrdinalIgnoreCase);
    }

    private static void CapturePlaySfx(string __0, bool __1, bool __2, float __3)
    {
        if (Suppressed || Encounter == Guid.Empty || skillAudioDepth > 0 || IsSuppressedSfx(__0)) return;
        try
        {
            string clip = TrimFxText(__0, 48);
            if (clip.Length == 0) return;
            long now = Environment.TickCount64;
            if (string.Equals(clip, lastSfxClip, StringComparison.Ordinal) && now - lastSfxTick < 45) return;
            lastSfxClip = clip;
            lastSfxTick = now;
            int volX100 = Math.Clamp((int)Math.Round(__3 * 100f), 1, 200);
            int flags = (__1 ? 1 : 0) | (__2 ? 2 : 0);
            PushFx(new object[] { ++fxSeq, 11, clip, volX100, flags });
        }
        catch { }
    }

    private static bool IsPrivateHostRewardLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        // Block Host's private item drops ("gained Wild boar skin x1", "获得野猪皮x1") from leaking into Guest fx kind=14.
        bool hasGained = line.IndexOf("gained ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("获得", StringComparison.Ordinal) >= 0;
        if (!hasGained) return false;
        // Preserve martial skill EXP lines ("<Name>'s <Skill> gained 6 EXP").
        bool isSkillExp = (line.IndexOf("'s ", StringComparison.Ordinal) >= 0 || line.IndexOf("的", StringComparison.Ordinal) >= 0) &&
                          (line.IndexOf("EXP", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("经验", StringComparison.Ordinal) >= 0);
        if (isSkillExp) return false;
        // Preserve shared combat morale/courage/spirit/rage notifications.
        if (line.IndexOf("Courage", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("Spirit", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("Morale", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("Rage", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("勇气", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("战意", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("士气", StringComparison.Ordinal) >= 0)
            return false;
        // Everything else with "gained "/"获得" (e.g., "gained Wild boar skin x1", "Vinegar Shrimp gained 28 EXP") is Host-private.
        return true;
    }

    private static bool IsToastNotificationLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        if (IsPrivateHostRewardLog(line)) return false;
        // Suppress raw hit-by-hit cast/damage/dodge/block spam from left-middle floating toasts.
        if (line.IndexOf("has used", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("takes ", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("points of damage", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("dodged", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("blocked", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("使用了", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("点伤害", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("闪避了", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("格挡了", StringComparison.Ordinal) >= 0)
            return false;
        return line.IndexOf("EXP", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("increased", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("gained", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("Courage", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("Spirit", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("Morale", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("Rage", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("defeated", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("wins", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("level", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("经验", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("提升", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("获得", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("勇气", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("战意", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("士气", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("击败", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("胜利", StringComparison.Ordinal) >= 0 ||
               line.IndexOf("升级", StringComparison.Ordinal) >= 0;
    }

    private static void CaptureLeftLog(string __0)
    {
        if (Suppressed || Encounter == Guid.Empty || inLeaveBattle || capturingRewards || string.IsNullOrWhiteSpace(__0)) return;
        try
        {
            string line = TrimFxText(__0, 180);
            if (!IsToastNotificationLog(line)) return;
            long now = Environment.TickCount64;
            if (string.Equals(line, lastLogLine, StringComparison.Ordinal) && now - lastLogTick < 40) return;
            lastLogLine = line;
            lastLogTick = now;
            PushFx(new object[] { ++fxSeq, 14, line });
        }
        catch { }
    }

    private static void CapturePlaySpecial(Vector3Int __0)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try
        {
            PushFx(new object[] { ++fxSeq, 12, __0.x, __0.y });
        }
        catch { }
    }

    private static void CaptureSimpleAnim(ActorViewElemenetAdapator __instance, ActorViewElemenetAdapator.SimpleAnimType __0, float __1)
    {
        if (Suppressed || Encounter == Guid.Empty || __instance == null) return;
        try
        {
            var id = Id(__instance.cachedActor);
            if (!id.HasValue) return;
            int durMs = Math.Clamp((int)Math.Round(__1 * 1000f), 20, 2000);
            PushFx(new object[] { ++fxSeq, 13, id.Value, (int)__0, durMs });
        }
        catch { }
    }

    private static void Damage(BattleActor __instance, int __0, BattleActor __1)
    {
        if (Suppressed || Encounter == Guid.Empty) return;
        try { Event("damage", new { actor = Id(__1), target = Id(__instance), amount = __0,
            hpAfter = __instance.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp) }); }
        catch (Exception ex) { Fault(ex); }
    }

    private static void StoryBegin() { if (!Suppressed) Event("story-start-battle"); }
    private static void StoryEnd() { if (!Suppressed) Event("story-common-battle-end"); }

    private static void Fault(Exception ex)
    {
        Latest = "";
        long now = Environment.TickCount64;
        if (now < lastError) return;
        lastError = now + 5000;
        Event("observation-error", ex.GetType().Name + ": " + ex.Message);
    }

    private static void Event(string kind, object details = null)
    {
        if (fileFault || (++lines > 4000 && (kind == "state" || kind == "move" || kind == "cast" || kind == "damage"))) return;
        if (Environment.TickCount64 < retryFileAt) { missedEvents++; return; }
        try
        {
            string line = JsonSerializer.Serialize(new { utc = DateTime.UtcNow, pid = Environment.ProcessId,
                role, encounter = Encounter, kind, details });
            string gap = missedEvents == 0 ? "" : JsonSerializer.Serialize(new { utc = DateTime.UtcNow,
                pid = Environment.ProcessId, role, encounter = Encounter, kind = "trace-gap", details = missedEvents }) + Environment.NewLine;
            File.AppendAllText(path, gap + line + Environment.NewLine);
            missedEvents = 0;
        }
        catch (IOException ex)
        {
            if (missedEvents++ == 0) log?.LogWarning("Native battle trace interrupted: " + ex.Message);
            retryFileAt = Environment.TickCount64 + 250;
        }
        catch (Exception ex) { fileFault = true; log?.LogWarning("Battle observer evidence unavailable: " + ex.Message); }
    }

    internal static void Stop()
    {
        hooks?.UnpatchSelf();
        hooks = null;
        leavingManager = IntPtr.Zero;
        nextDiscovery = 0;
        Encounter = Guid.Empty;
        CompletedEncounter = Guid.Empty;
        CompletedState = "";
        CompletedRewards = "";
        Latest = "";
        outcome = null;
        roamingMap = 0;
        ResetCapture();
        ResetBattleKungfuCapture();
        Suppressed = false;
    }
}

