using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.QA;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop.Battle;

// Stage 1+2 Join-side native mirror battle controller for Class A Lost Forest (rmap=1400, mode=1) encounters.
// Mirrors Host's arena visually inside a local BattleMode.Instant BattleManager using detached actors only,
// and in Stage 2 unlocks native grid/skill/Rest input for mirror actor -1 during Join's offered turn,
// intercepting native commits and forwarding validated commands to Host via NativeDefenceGate.
internal static class MirrorBattleController
{
    private const int ZoneHalfExtent = 12;
    private const long ExitTimeoutMs = 5000;

    private static ManualLogSource log;
    private static Harmony hooks;
    private static bool initialized, enabled, isHost;
    private static PropertyInfo probeSuppressedProp;
    private static FieldInfo runtimeConnectedField;

    private static readonly MirrorStateTracker tracker = new();
    private static readonly MirrorDelayedExit delayedExit = new();
    private static readonly MirrorPresentationQueue presentation = new();
    private static readonly MirrorOptimisticMove optimisticMove = new();
    private static readonly Dictionary<int, BattleActor> mirrorActors = new();
    private static readonly Dictionary<int, BattleActor> dyingActorLookup = new();
    private static readonly List<BattleActor> dyingActors = new();

    // Stage 2 native input state
    private static bool turnUnlocked, pendingLock, hasTurnStartPos;
    private static Vector3Int turnStartPos;
    private static Guid unlockedEncounter;
    private static string unlockedTicket;
    private static readonly List<string> unlockedOptions = new();
    private static Func<Guid, string, string, bool> submitCommand;

    private static Guid failedEncounter;
    private static bool exiting;
    private static Guid exitingEncounter;
    private static string exitReason;
    private static long exitStartedAt;
    private static bool initialActorsSpawned;
    private static bool replayingFx, knockoutShown, bannerShown;
    private static bool cameraFocusedByMirror, screenDarkenedByMirror;
    private static bool replayedLiveSkillExpLog;
    private static int fxReplayedCount;
    private static string lastReplayedSfxClip;
    private static long lastReplayedSfxTick;

    // Stage 4 + v24: deferred reward & vitals sync state for clean mirror exits
    private static Guid pendingWinEncounter;
    private static long pendingWinUntil;
    private static string pendingWinSnapshot;
    private static string pendingWinReason;
    private static string lastTerminalSnapshotJson;
    private static Guid lastCompletedEncounter;
    private static string lastCompletedRewards;
    private const long PendingRewardWindowMs = 15000;

    // Pre-battle invariants & Join roaming state
    private static int savedRegistryCount, savedInstanceCounter, savedTeamSize, savedHp, savedEp;
    private static Vector3Int savedRoamingPos;
    private static bool hasSavedRoamingPos;

    internal static bool MirrorActive => tracker.Active && !exiting;
    internal static bool Guarded => tracker.Active || exiting;

    internal static void ClearPendingPostBattle()
    {
        if (pendingWinEncounter != Guid.Empty)
            log?.LogInfo($"REWARD CLEAR-STALE encounter={pendingWinEncounter:N} reason=new-battle-started");
        pendingWinEncounter = Guid.Empty;
        pendingWinSnapshot = null;
        pendingWinReason = null;
    }

    internal static void Initialize(bool mirrorEnabled, bool hostRole, Type battleRuntimeType, ManualLogSource logger)
    {
        if (initialized) return;
        log = logger;
        enabled = mirrorEnabled;
        isHost = hostRole;
        initialized = true;
        if (!enabled) return;

        try
        {
            var diagAsm = battleRuntimeType?.Assembly
                ?? AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a => a.GetName().Name == "HerosAdventureCoop.Diagnostics");
            var probeType = diagAsm?.GetType("HerosAdventureCoop.BattleProbe", false);
            probeSuppressedProp = probeType?.GetProperty("Suppressed", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            runtimeConnectedField = battleRuntimeType?.GetField("connected", BindingFlags.Static | BindingFlags.NonPublic);
            if (probeSuppressedProp == null)
                throw new MissingMemberException("HerosAdventureCoop.BattleProbe.Suppressed");

            hooks = new Harmony("local.herosadventure.coop.mirrorbattle");

            // Entry intercept
            PatchPrefix(typeof(BattleManager), "ApplyInstantBattleData", new[] { typeof(bool) }, nameof(PrefixApplyInstantBattleData));
            PatchPostfix(typeof(BattleManager), "BattleStart", Type.EmptyTypes, nameof(PostfixBattleStart));

            // Freeze local simulation / AI / zone extension / premature finish while MirrorActive
            PatchPrefix(typeof(BattleManager), "OnBattleActorsActionRec", null, nameof(PrefixFreezeWhenMirror));
            PatchPrefix(typeof(BattleManager), "BattleZoneExtend", Type.EmptyTypes, nameof(PrefixFreezeZoneExtend));
            PatchPrefix(typeof(BattleManager), "CheckBattleResult", Type.EmptyTypes, nameof(PrefixFreezeWhenMirror));
            PatchPrefix(typeof(BattleManager), "BattleComplete", null, nameof(PrefixFreezeWhenMirror));
            PatchPrefix(typeof(BattleControl), "AILogic", Type.EmptyTypes, nameof(PrefixFreezeAILogic));

            // Stage 2: conditional native input unlock & command interception on Join
            PatchPrefix(typeof(BattleControl), "Update", Type.EmptyTypes, nameof(PrefixBattleControlUpdate));
            PatchPrefix(typeof(BattleControl), "CouldInteractive", Type.EmptyTypes, nameof(PrefixCouldInteractive));
            PatchPrefix(typeof(BattleManager), "MoveActiveActorTo", null, nameof(PrefixMoveActiveActorTo));
            PatchPrefix(typeof(BattleManager), "CastActionForActiveActor", null, nameof(PrefixCastActionForActiveActor));
            PatchPrefix(typeof(BattleControl), "OnRestButton", Type.EmptyTypes, nameof(PrefixOnRestOrWaitButton));
            PatchPrefix(typeof(BattleControl), "OnWaitButton", Type.EmptyTypes, nameof(PrefixOnRestOrWaitButton));

            // Block unsupported stock battle buttons while MirrorActive
            foreach (var blockedBtn in new[]
            {
                "OnSurrenderButton", "InstantSurrender", "OnRetreatCommand", "OnUseItemButton",
                "OnUseItemConfirmed", "OnHidWepButton", "OnHidWepConfirm", "OnFocusButton",
                "OnDefenceButton", "OnSpeedEnhanceButton", "OnAssistButton", "OnHealButton",
                "OnBreathButton", "OnPoisonButton", "OnAntidoteButton",
                "OnInternalKungfuSelectButton", "OnInternalKungfuSelectConfirm",
                "OnUniqueKungfuSelectButton", "OnUniqueKungfuSelectConfirm"
            })
                PatchPrefix(typeof(BattleControl), blockedBtn, null, nameof(PrefixFreezeWhenMirror));
            PatchPrefix(typeof(BattleManager), "InstantSurrender", Type.EmptyTypes, nameof(PrefixFreezeWhenMirror));

            // Exit / side-effect guards while MirrorActive || exiting
            PatchPrefix(typeof(PlayerTeamManager), "AddBattleExp", new[] { typeof(int), typeof(bool) }, nameof(PrefixGuardSideEffect));
            PatchPrefix(typeof(PlayerTeamManager), "AddLivingExp", new[] { typeof(int), typeof(bool) }, nameof(PrefixGuardSideEffect));
            PatchPrefix(typeof(PlayerTeamManager), "PickupPack", null, nameof(PrefixGuardSideEffect));
            PatchPrefix(typeof(PlayerTeamManager), "ApplyMoodWithPresetInfo", new[] { typeof(string), typeof(Il2CppSystem.Decimal) }, nameof(PrefixGuardSideEffect));
            PatchPrefix(typeof(PlayerTeamManager), "ApplyMoodWithPresetInfo", new[] { typeof(string), typeof(int) }, nameof(PrefixGuardSideEffect));
            PatchPrefix(typeof(PlayerTeamManager), "ApplyMoralPreset", new[] { typeof(string), typeof(bool) }, nameof(PrefixGuardSideEffect));
            PatchPrefix(typeof(StoryManager), "OnCommonBattleEnd", null, nameof(PrefixGuardSideEffect));

            // v28: Reset sticky BattleFinishResult / banner / mirror state on save-load so a prior death never loops.
            TryPatchAllPrefixes(typeof(SaveManager), "Load", nameof(PrefixResetOnSaveLoad));
            TryPatchAllPrefixes(typeof(GameManager), "LoadGame", nameof(PrefixResetOnSaveLoad));
        }
        catch (Exception e)
        {
            enabled = false;
            hooks?.UnpatchSelf();
            hooks = null;
            log?.LogError("MIRROR ERROR stage=init reason=" + e.GetBaseException().Message);
        }
    }

    internal static void Shutdown()
    {
        try
        {
            if (tracker.Active || exiting)
                ForceCleanup("shutdown");
        }
        catch { }
        SetProbeSuppressed(false);
        hooks?.UnpatchSelf();
        hooks = null;
        submitCommand = null;
        initialized = false;
    }

    internal static void Tick(
        Guid invitation,
        string remoteState,
        string completedState,
        Guid completedEncounter,
        string completedRewards,
        int roamingMapLatch,
        string gateEvidence,
        Func<Guid, string, string, bool> submitAction)
    {
        if (!enabled) return;
        submitCommand = submitAction;
        lastCompletedEncounter = completedEncounter;
        lastCompletedRewards = completedRewards;

        if (exiting)
        {
            FinishPendingExit();
            return;
        }

        if (pendingWinEncounter != Guid.Empty && !tracker.Active)
        {
            if (Environment.TickCount64 > pendingWinUntil)
            {
                Guid enc = pendingWinEncounter;
                string snap = pendingWinSnapshot;
                string rsn = pendingWinReason;
                pendingWinEncounter = Guid.Empty;
                pendingWinSnapshot = null;
                pendingWinReason = null;
                if (!string.IsNullOrEmpty(snap) && RoamingManager.HasInstance && RoamingManager.IsRoamingMode)
                    MirrorRewardSync.TryApplyVitalsOnly(enc, snap, rsn ?? "outcome:Win", log);
            }
            else if (completedEncounter == pendingWinEncounter &&
                     !string.IsNullOrEmpty(completedRewards) &&
                     RoamingManager.HasInstance && RoamingManager.IsRoamingMode)
            {
                var outcomeResult = MirrorRewardSync.TryApply(pendingWinEncounter, completedRewards, log, pendingWinSnapshot, pendingWinReason ?? "outcome:Win", skipSkillExpLog: replayedLiveSkillExpLog);
                if (outcomeResult != MirrorRewardSyncOutcome.Deferred)
                {
                    pendingWinEncounter = Guid.Empty;
                    pendingWinSnapshot = null;
                    pendingWinReason = null;
                }
            }
        }

        if (invitation == Guid.Empty)
            failedEncounter = Guid.Empty;

        bool linkReady = runtimeConnectedField != null && runtimeConnectedField.GetValue(null) is bool b && b;

        if (tracker.Active)
        {
            if (delayedExit.Active)
            {
                turnUnlocked = false;
                var delayedMgr = LiveManager();
                if (pendingLock)
                {
                    pendingLock = false;
                    LockMirrorInput(delayedMgr);
                }
                if (delayedMgr)
                    ApplyIncomingSnapshots(delayedMgr, remoteState, completedState);
                bool userDismissed = Input.GetMouseButtonDown(0) ||
                    Input.GetKeyDown(KeyCode.Space) ||
                    Input.GetKeyDown(KeyCode.Return) ||
                    Input.GetKeyDown(KeyCode.Escape);
                bool bannerFinished = false;
                try { bannerFinished = BattleUI.HasInstance() && BattleUI.Instance != null && BattleUI.Instance.m_bannerDisplayFinished; }
                catch { }
                if (delayedExit.ShouldExitNow(linkReady, invitation, tracker.Encounter, Environment.TickCount64, userDismissed, bannerFinished, out var delayedReason))
                {
                    RestoreTimeScale();
                    DismissMirrorResultBanner();
                    ExitMirror(delayedReason);
                    return;
                }
                return;
            }

            if (presentation.EndingPending)
            {
                if (!linkReady)
                {
                    ExitMirror("link-drop");
                    return;
                }
                if (invitation != Guid.Empty && invitation != tracker.Encounter)
                {
                    ExitMirror("encounter-changed");
                    return;
                }
                var endingMgr = LiveManager();
                if (!endingMgr)
                {
                    if (RoamingManager.HasInstance && RoamingManager.IsRoamingMode)
                    {
                        log?.LogWarning($"MIRROR ENDING ABORT reason=no-battle-manager waitingFx={presentation.WaitingLethalFx} knockout={knockoutShown} banner={bannerShown}");
                        ExitMirror(presentation.EndingReason ?? "closed");
                    }
                    return;
                }
                if (pendingLock)
                {
                    pendingLock = false;
                    LockMirrorInput(endingMgr);
                }
                if (!string.IsNullOrEmpty(completedState)) lastTerminalSnapshotJson = completedState;
                else if (!string.IsNullOrEmpty(remoteState)) lastTerminalSnapshotJson = remoteState;
                // v29: Keep applying incoming remoteState/completedState snapshots while waiting for
                // delayed lethal fx (VFX, Critical damage text, HitEffect, kind=7 KNOCKOUT) so Guest
                // killing blows replay every BattleView event before Knockout -> ResultBanner -> Exit.
                ApplyIncomingSnapshots(endingMgr, remoteState, completedState);
                long nowEndingTick = Environment.TickCount64;
                presentation.TickEndingWait(nowEndingTick);
                PumpPresentationQueue(endingMgr, nowEndingTick);
                return;
            }

            if (tracker.ShouldExit(invitation, linkReady, remoteState, completedState, out var reason))
            {
                if (MirrorDelayedExit.IsDelayableOutcome(reason))
                {
                    if (!string.IsNullOrEmpty(completedState)) lastTerminalSnapshotJson = completedState;
                    else if (!string.IsNullOrEmpty(remoteState)) lastTerminalSnapshotJson = remoteState;
                    var terminalMgr = LiveManager();
                    ApplyIncomingSnapshots(terminalMgr, remoteState, completedState);
                    turnUnlocked = false;
                    pendingLock = true;
                    LockMirrorInput(terminalMgr);
                    long nowTermTick = Environment.TickCount64;
                    bool waitForFx = !presentation.KnockoutFxSeen && invitation != Guid.Empty;
                    presentation.BeginEnding(reason, nowTermTick, waitForFx);
                    log?.LogInfo($"MIRROR ENDING START encounter={tracker.Encounter:N} reason={reason} waitFx={presentation.WaitingLethalFx} koSeen={presentation.KnockoutFxSeen}");
                    PumpPresentationQueue(terminalMgr, nowTermTick);
                    return;
                }
                ExitMirror(reason);
                return;
            }

            if (string.IsNullOrEmpty(remoteState)) return;
            var manager = LiveManager();
            if (!manager) return;

            if (pendingLock)
            {
                pendingLock = false;
                LockMirrorInput(manager);
            }

            try
            {
                if (!initialActorsSpawned)
                {
                    SpawnAllKnownActors(manager);
                    initialActorsSpawned = true;
                }
                if (MirrorSnapshot.TryParse(remoteState, out var snap, out _))
                {
                    var diff = tracker.Apply(snap, remoteState);
                    if (diff != null)
                        EnqueueDiffToPresentation(manager, diff);
                    if (snap.HasTerminalOutcome)
                    {
                        lastTerminalSnapshotJson = remoteState;
                        string termReason = "outcome:" + snap.Outcome;
                        if (MirrorDelayedExit.IsDelayableOutcome(termReason))
                        {
                            turnUnlocked = false;
                            pendingLock = true;
                            LockMirrorInput(manager);
                            long nowTermTick = Environment.TickCount64;
                            bool waitForFx = !presentation.KnockoutFxSeen && invitation != Guid.Empty;
                            presentation.BeginEnding(termReason, nowTermTick, waitForFx);
                            log?.LogInfo($"MIRROR ENDING START encounter={tracker.Encounter:N} reason={termReason} waitFx={presentation.WaitingLethalFx} koSeen={presentation.KnockoutFxSeen}");
                            PumpPresentationQueue(manager, nowTermTick);
                            return;
                        }
                        ExitMirror(termReason);
                        return;
                    }
                }
                long nowTick = Environment.TickCount64;
                if (optimisticMove.IsExpired(nowTick))
                {
                    optimisticMove.Reset();
                    ReconcileJoinActorToAuthoritative(manager);
                }
                PumpPresentationQueue(manager, nowTick);
                if (!presentation.EndingPending && !delayedExit.Active && (tracker.HasNativeFx || !presentation.IsBusy(nowTick)))
                    UpdateMirrorTurnInput(manager, gateEvidence);
            }
            catch (Exception e)
            {
                log?.LogError("MIRROR ERROR stage=sync reason=" + e.GetBaseException().Message);
                failedEncounter = tracker.Encounter;
                ExitMirror("sync-error");
            }
            return;
        }

        if (invitation == Guid.Empty || invitation == failedEncounter || !linkReady) return;

        bool isRoaming = RoamingManager.HasInstance && RoamingManager.IsRoamingMode;
        bool inNativeBattle = BattleManager.HasInstance && !isRoaming;
        bool inDialog = GameManager.IsLoadingMap ||
            (RoamingManager.HasInstance && (RoamingManager.IsTeleporting || RoamingManager.IsInStory || RoamingManager.PrepareToBattle)) ||
            NpcBigTalk.IsShowing() ||
            (InteractiveUi.HasInstance() && InteractiveUi.IsActive());

        if (!MirrorStateTracker.ShouldEnter(invitation, enabled, isRoaming, roamingMapLatch, inNativeBattle, inDialog, remoteState, out var initialSnap, out _))
            return;

        EnterMirror(invitation, initialSnap, remoteState);
    }

    private static void PlayMirrorKnockout(string outcomeReason)
    {
        if (knockoutShown) return;
        knockoutShown = true;
        try
        {
            if (BattleUI.HasInstance() && BattleUI.Instance != null)
            {
                try
                {
                    var koAnim = BattleUI.Instance.finishAttackAnimation;
                    if (koAnim != null && koAnim.gameObject != null && !koAnim.gameObject.activeSelf)
                        koAnim.gameObject.SetActive(true);
                }
                catch { }
                BattleUI.Instance.StartCoroutine(BattleUI.Instance.FinishAttackPerform());
                log?.LogInfo($"MIRROR KNOCKOUT shown outcome={outcomeReason} durationMs={MirrorPresentationQueue.KnockoutDurationMs}");
            }
            else
            {
                log?.LogInfo($"MIRROR KNOCKOUT skipped reason=no-battle-ui outcome={outcomeReason}");
            }
        }
        catch (Exception e)
        {
            log?.LogWarning("MIRROR KNOCKOUT error: " + e.GetBaseException().Message);
        }
    }

    private static void ResetNativeBattleResultState()
    {
        // Critical fix for reload death-screen loop: BattleManager.battleFinishResult is a static field
        // that retains BattleFinishResult.Lose across save reloads and causes SwitchInstantBattle(false)
        // to send the player back to Game Over even after subsequent victories.
        try
        {
            BattleManager.battleFinishResult = BattleFinishResult.Win;
            BattleManager.playerIsRetreated = false;
            BattleManager.customWinLoseConditionMatched = -1;
        }
        catch { }
    }

    private static void ClearBattleUiBanners()
    {
        try
        {
            if (!BattleUI.HasInstance() || BattleUI.Instance == null) return;
            var ui = BattleUI.Instance;
            if (ui.winBanner != null) ui.winBanner.SetActive(false);
            if (ui.loseBanner != null) ui.loseBanner.SetActive(false);
            if (ui.retreatBanner != null) ui.retreatBanner.SetActive(false);
        }
        catch { }
    }

    private static void ShowMirrorResultBanner(string outcomeReason)
    {
        RestoreTimeScale();
        ResetNativeBattleResultState();
        ClearBattleUiBanners();
        try
        {
            var audio = GlobalAudioManager.Instance;
            if (audio != null && audio.bgmManager != null)
                audio.bgmManager.StopBgm(0.35f, 0f);
        }
        catch { }
        try
        {
            if (!BattleUI.HasInstance() || BattleUI.Instance == null)
            {
                log?.LogInfo($"MIRROR RESULT BANNER skipped reason=no-battle-ui outcome={outcomeReason}");
                return;
            }
            var result = string.Equals(outcomeReason, "outcome:Win", StringComparison.Ordinal)
                ? BattleFinishResult.Win
                : BattleFinishResult.Lose;
            BattleUI.Instance.BattleResultBanner(result);
            bannerShown = true;
            log?.LogInfo($"MIRROR RESULT BANNER shown outcome={result} music=native-banner-sfx fallbackMs={MirrorDelayedExit.ResultFallbackTimeoutMs}");
        }
        catch (Exception e)
        {
            log?.LogWarning("MIRROR RESULT BANNER error: " + e.GetBaseException().Message);
        }
    }

    private static void DismissMirrorResultBanner()
    {
        try
        {
            if (BattleUI.HasInstance() && BattleUI.Instance != null)
                BattleUI.Instance.OnBannerClicked(true);
        }
        catch { }
        ClearBattleUiBanners();
        ResetNativeBattleResultState();
    }

    private static void RestoreTimeScale()
    {
        try
        {
            if (Math.Abs(Time.timeScale - 1f) > 0.001f)
                Time.timeScale = 1f;
        }
        catch { }
    }

    private static void ResetMirrorCameraAndScreen()
    {
        if (cameraFocusedByMirror)
        {
            cameraFocusedByMirror = false;
            try
            {
                var focuser = CameraFocuser.Instance ?? CameraFocuser.instance;
                if (focuser != null) focuser.SetFocus(false, 0f, 0f);
            }
            catch { }
        }
        if (screenDarkenedByMirror)
        {
            screenDarkenedByMirror = false;
            try
            {
                if (ScreenDarker.HasInstance() && ScreenDarker.Instance != null)
                    ScreenDarker.Instance.Clear();
            }
            catch { }
        }
    }

    private static void RestoreRoamingBgm()
    {
        RestoreTimeScale();
        try
        {
            if (MapManager.HasInstance && MapManager.Instance != null &&
                RoamingManager.HasInstance && RoamingManager.IsRoamingMode)
            {
                int mapId = MapManager.Instance.GetCurMapID();
                if (mapId > 0)
                    MapManager.Instance.PlayMapBgm(mapId, false);
            }
        }
        catch { }
    }

    private static void ApplyIncomingSnapshots(BattleManager manager, string remoteState, string completedState)
    {
        if (!manager) return;
        try
        {
            if (!initialActorsSpawned)
            {
                SpawnAllKnownActors(manager);
                initialActorsSpawned = true;
            }
            if (!string.IsNullOrEmpty(remoteState) && MirrorSnapshot.TryParse(remoteState, out var remoteSnap, out _))
            {
                var diff = tracker.Apply(remoteSnap, remoteState);
                if (diff != null) EnqueueDiffToPresentation(manager, diff);
            }
            if (!string.IsNullOrEmpty(completedState) &&
                !string.Equals(completedState, remoteState, StringComparison.Ordinal) &&
                MirrorSnapshot.TryParse(completedState, out var compSnap, out _))
            {
                var diff = tracker.Apply(compSnap, completedState);
                if (diff != null) EnqueueDiffToPresentation(manager, diff);
            }
        }
        catch { }
    }

    private static void UpdateMirrorTurnInput(BattleManager manager, string gateEvidence)
    {
        if (tracker.CurrentTurn == -1 &&
            mirrorActors.TryGetValue(-1, out var joinActor) && joinActor != null &&
            MirrorInputMapper.TryParseGateOffer(gateEvidence, out var offer) &&
            offer.Encounter == tracker.Encounter)
        {
            if (!turnUnlocked || !string.Equals(unlockedTicket, offer.Ticket, StringComparison.Ordinal))
                UnlockMirrorTurn(manager, joinActor, offer);
            return;
        }

        if (tracker.CurrentTurn != -1)
            hasTurnStartPos = false;
        if (turnUnlocked)
            LockMirrorInput(manager);
    }

    private static void UnlockMirrorTurn(BattleManager manager, BattleActor joinActor, MirrorGateOffer offer)
    {
        var control = BattleControl.instance;
        if (!control) return;

        unlockedEncounter = offer.Encounter;
        unlockedTicket = offer.Ticket;
        unlockedOptions.Clear();
        unlockedOptions.AddRange(offer.Options);
        pendingLock = false;

        WuLin.StateMachine.ActiveActorStateMachineData sm = null;
        bool hasMoveOffer = false;

        bool smReady = RunUnlockSubstage("sm-init", () =>
        {
            if (!optimisticMove.Active)
                ReconcileJoinActorToAuthoritative(manager);
            if (!hasTurnStartPos)
            {
                turnStartPos = joinActor.actorPositionInt;
                hasTurnStartPos = true;
            }
            sm = new WuLin.StateMachine.ActiveActorStateMachineData();
            sm.actor = joinActor;
            sm.startPos = turnStartPos;
            sm.totalMove = joinActor.battleActorProp != null ? joinActor.battleActorProp.Move : 3;
            sm.hpBeforeAction = joinActor.battleActorProp != null ? joinActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Hp) : 1;
            sm.epBeforeAction = joinActor.battleActorProp != null ? joinActor.battleActorProp.GetProp(BattleActor.BattleActorPropTypes.Ep) : 0;

            var area = new Il2CppSystem.Collections.Generic.Dictionary<Vector3Int, int>();
            area[joinActor.actorPositionInt] = 0;
            for (int i = 0; i < offer.Options.Length; i++)
            {
                if (MirrorInputMapper.TryParseMove(offer.Options[i], out int mx, out int my))
                {
                    area[new Vector3Int(mx, my, joinActor.actorPositionInt.z)] = 1;
                    hasMoveOffer = true;
                }
            }
            sm.area = area;

            var availSkills = new Il2CppSystem.Collections.Generic.List<KungfuInstance>();
            var seenSkillIds = new HashSet<int>();
            bool addedBasic = false;
            try
            {
                var basics = joinActor.GetAllBasicAttacks();
                if (basics != null)
                {
                    for (int i = 0; i < basics.Count; i++)
                        if (basics[i] != null && seenSkillIds.Add(basics[i].TempleteUid))
                        {
                            availSkills.Add(basics[i]);
                            addedBasic = true;
                        }
                }
            }
            catch { }
            if (!addedBasic)
            {
                try
                {
                    var allBasics = BaseDataClass.GetGameData<GameData.KungfuDataScriptObject>()?.allBasicAttack;
                    var owner = joinActor.info?.characterInstance;
                    if (allBasics != null && owner != null)
                    {
                        for (int i = 0; i < allBasics.Count && i < 16; i++)
                        {
                            var kd = allBasics[i];
                            if (kd == null || kd.Uid <= 0 || !kd.IsBasicAttack) continue;
                            var inst = new KungfuInstance(kd.Uid, 1);
                            inst.InitKungFu(owner);
                            if (inst.Templete != null && !joinActor.IsKungfuNeedRemoveWeaponToCast(inst) && seenSkillIds.Add(inst.TempleteUid))
                                availSkills.Add(inst);
                        }
                    }
                }
                catch { }
            }
            var kfs = joinActor.info?.characterInstance?.KungfuInstances;
            if (kfs != null)
            {
                for (int i = 0; i < kfs.Count; i++)
                    if (kfs[i] != null && seenSkillIds.Add(kfs[i].TempleteUid)) availSkills.Add(kfs[i]);
            }
            sm.avalibleKungfuInstances = availSkills;

            manager.selectedActor = joinActor;
            manager.activeActorStateMachineData = sm;
            control.m_AiLock = false;
            if (control.cam == null)
                control.cam = Camera.main;
            turnUnlocked = true;
        });

        if (smReady && sm != null)
        {
            RunUnlockSubstage("draw-buttons", () =>
            {
                if (!BattleUI.HasInstance()) return;
                control.ClearAllButtons();
                control.DrawActionButtons(sm);
            });

            RunUnlockSubstage("change-state", () =>
            {
                // v35: Clear stale move marks BEFORE ChangeState(Moving) so the fresh
                // native diamond highlights created inside ChangeState are preserved, not erased.
                try { BattleView.Instance?.ClearMoveTileMarks(); } catch { }
                try { MapColorMark.Instance?.Clear((MapColorMark.EM_MARK_LAYER)0); } catch { }
                control.ChangeState(hasMoveOffer
                    ? BattleControl.ActorControlState.Moving
                    : BattleControl.ActorControlState.BehaviourSelecting);
            });

            RunUnlockSubstage("move-marks", () =>
            {
                if (!hasMoveOffer) return;
                control.ShowMoveAreaMark();
                // Ensure tile marks are actually drawn on MapColorMark layer 0 even if
                // ShowMoveAreaMark only toggled visibility without populating after a clear.
                try
                {
                    var mark = MapColorMark.Instance;
                    if (mark != null && (mark.mMarkListMove == null || mark.mMarkListMove.Count == 0))
                        BattleView.Instance?.CreateMoveTileMarks(false);
                }
                catch { }
            });

            RunUnlockSubstage("display-info", () =>
            {
                if (BattleUI.HasInstance())
                    BattleUI.Instance.DisplayActorInfo(joinActor);
            });
        }

        UpdateTurnFocus(-1);
        log?.LogInfo($"MIRROR TURN UNLOCKED ticket={offer.Ticket} options={string.Join(",", offer.Options)}");
    }

    private static bool RunUnlockSubstage(string substage, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e)
        {
            log?.LogWarning($"MIRROR ERROR stage=unlock-ui substage={substage} reason={e.GetBaseException().Message}\n{e.StackTrace}");
            return false;
        }
    }

    private static void LockMirrorInput(BattleManager manager)
    {
        turnUnlocked = false;
        pendingLock = false;
        unlockedEncounter = Guid.Empty;
        unlockedTicket = null;
        unlockedOptions.Clear();
        try
        {
            if (manager != null)
            {
                manager.activeActorStateMachineData = null;
                manager.selectedActor = null;
            }
            var control = BattleControl.instance;
            if (control)
            {
                if (BattleUI.HasInstance())
                    control.ClearAllButtons();
                control.ChangeState(BattleControl.ActorControlState.None);
            }
            try { BattleView.Instance?.ClearMoveTileMarks(); } catch { }
            var mark = MapColorMark.Instance;
            if (mark != null)
                mark.Clear((MapColorMark.EM_MARK_LAYER)0);
        }
        catch { }
    }

    private static void SubmitMirrorCommand(BattleManager manager, string command)
    {
        string ticket = unlockedTicket;
        Guid encounter = unlockedEncounter;
        if (!turnUnlocked || string.IsNullOrEmpty(ticket) || encounter == Guid.Empty || submitCommand == null)
        {
            log?.LogWarning($"MIRROR INPUT REJECTED cmd={command} reason=no-active-ticket");
            return;
        }

        // Immediately close input acceptance for this frame, but defer clearing native
        // BattleManager.selectedActor / activeActorStateMachineData to the next Tick so
        // the current BattleControl.Update() frame finishes without a NullReferenceException.
        turnUnlocked = false;
        unlockedEncounter = Guid.Empty;
        unlockedTicket = null;
        unlockedOptions.Clear();
        pendingLock = true;

        bool accepted = false;
        try { accepted = submitCommand(encounter, ticket, command); }
        catch (Exception e)
        {
            log?.LogWarning($"MIRROR INPUT REJECTED cmd={command} reason=exception:{e.GetBaseException().Message}");
            return;
        }

        if (accepted)
            log?.LogInfo($"MIRROR INPUT SUBMITTED cmd={command} ticket={ticket}");
        else
        {
            optimisticMove.Reset();
            ReconcileJoinActorToAuthoritative(manager);
            log?.LogWarning($"MIRROR INPUT REJECTED cmd={command} reason=gate-declined");
        }
    }

    private static void ReconcileJoinActorToAuthoritative(BattleManager manager)
    {
        try
        {
            if (manager == null || !mirrorActors.TryGetValue(-1, out var joinActor) || joinActor == null) return;
            if (tracker.KnownActors.TryGetValue(-1, out var auth))
            {
                var authPos = new Vector3Int(auth.X, auth.Y, joinActor.actorPositionInt.z);
                if (joinActor.actorPositionInt != authPos)
                    manager.MoveActorImmediate(joinActor, authPos, joinActor.actorDir);
            }
        }
        catch { }
    }

    private static void EnterMirror(Guid encounter, MirrorSnapshot initialSnap, string rawJson)
    {
        try
        {
            if (GameManager.Instance == null || !GameCharacterManager.HasInstance || !PlayerTeamManager.HasInstance || !RoamingManager.HasInstance)
                throw new InvalidOperationException("Required native managers unavailable");

            var save = GameCharacterManager.Instance.SaveData;
            var team = PlayerTeamManager.Instance;
            var playerData = team.PlayerDataInstance ?? throw new InvalidOperationException("PlayerDataInstance null");

            savedRegistryCount = save.createdCharacter.Count;
            savedInstanceCounter = save.createdInstanceCount;
            savedTeamSize = team.TeamSize;
            savedHp = playerData.CurHp;
            savedEp = playerData.CurEp;
            var roamPlayer = RoamingManager.Instance.player;
            hasSavedRoamingPos = roamPlayer != null;
            savedRoamingPos = roamPlayer != null ? roamPlayer.Pos : Vector3Int.zero;

            mirrorActors.Clear();
            dyingActorLookup.Clear();
            dyingActors.Clear();
            presentation.Reset();
            optimisticMove.Reset();
            RestoreTimeScale();
            ResetMirrorCameraAndScreen();
            ResetNativeBattleResultState();
            ClearBattleUiBanners();
            initialActorsSpawned = false;
            replayingFx = false;
            knockoutShown = false;
            bannerShown = false;
            replayedLiveSkillExpLog = false;
            fxReplayedCount = 0;
            lastReplayedSfxClip = null;
            lastReplayedSfxTick = 0;
            turnUnlocked = false;
            pendingLock = false;
            hasTurnStartPos = false;
            unlockedEncounter = Guid.Empty;
            unlockedTicket = null;
            unlockedOptions.Clear();
            exiting = false;
            exitingEncounter = Guid.Empty;
            exitReason = null;
            pendingWinEncounter = Guid.Empty;
            pendingWinSnapshot = null;
            pendingWinReason = null;
            lastTerminalSnapshotJson = null;
            delayedExit.Reset();

            SetProbeSuppressed(true);
            tracker.Begin(encounter, initialSnap, rawJson);

            GameManager.Instance.SwitchInstantBattle(true, false, false);
            log?.LogInfo($"MIRROR ENTER encounter={encounter:N} actors={initialSnap.Actors.Count} center=({initialSnap.CenterX},{initialSnap.CenterY})");
        }
        catch (Exception e)
        {
            log?.LogError("MIRROR ERROR stage=enter reason=" + e.GetBaseException().Message);
            failedEncounter = encounter;
            ForceCleanup("enter-error");
        }
    }

    private static void ExitMirror(string reason)
    {
        if (exiting) return;
        RestoreTimeScale();
        ResetMirrorCameraAndScreen();
        DismissMirrorResultBanner();
        delayedExit.Reset();
        presentation.Reset();
        optimisticMove.Reset();
        exiting = true;
        exitingEncounter = tracker.Encounter;
        exitReason = reason ?? "closed";
        exitStartedAt = Environment.TickCount64;
        log?.LogInfo($"MIRROR FX SUMMARY encounter={exitingEncounter:N} replayed={fxReplayedCount} knockout={knockoutShown} banner={bannerShown}");

        var manager = LiveManager();
        LockMirrorInput(manager);
        tracker.Reset();
        initialActorsSpawned = false;

        try
        {
            if (manager)
            {
                foreach (var kv in mirrorActors)
                    RemoveMirrorActor(manager, kv.Value);
                for (int i = 0; i < dyingActors.Count; i++)
                    RemoveMirrorActor(manager, dyingActors[i]);
            }
            mirrorActors.Clear();
            dyingActorLookup.Clear();
            dyingActors.Clear();

            if (manager)
            {
                ResetNativeBattleResultState();
                try { manager.LeaveBattleImmediately(); }
                catch (Exception e) { log?.LogWarning("MIRROR ERROR stage=leave-immediately reason=" + e.GetBaseException().Message); }
            }

            if (GameManager.Instance != null && (!RoamingManager.HasInstance || !RoamingManager.IsRoamingMode))
            {
                ResetNativeBattleResultState();
                try { GameManager.Instance.SwitchInstantBattle(false, false, false); }
                catch (Exception e) { log?.LogWarning("MIRROR ERROR stage=switch-exit reason=" + e.GetBaseException().Message); }
            }
        }
        catch (Exception e)
        {
            log?.LogError("MIRROR ERROR stage=exit reason=" + e.GetBaseException().Message);
        }

        FinishPendingExit();
    }

    private static void FinishPendingExit()
    {
        bool roamingRestored = RoamingManager.HasInstance && RoamingManager.IsRoamingMode && !LiveManager();
        bool timedOut = Environment.TickCount64 - exitStartedAt >= ExitTimeoutMs;
        if (!roamingRestored && !timedOut) return;

        bool ok = roamingRestored;
        string invariants = "unavailable";
        try
        {
            if (hasSavedRoamingPos && RoamingManager.HasInstance && RoamingManager.Instance.player != null)
            {
                var p = RoamingManager.Instance.player;
                if (p.Pos != savedRoamingPos)
                    p.UpdatePos(savedRoamingPos);
            }

            if (GameCharacterManager.HasInstance && PlayerTeamManager.HasInstance)
            {
                var save = GameCharacterManager.Instance.SaveData;
                var team = PlayerTeamManager.Instance;
                var playerData = team.PlayerDataInstance;
                bool regOk = save.createdCharacter.Count == savedRegistryCount;
                bool cntOk = save.createdInstanceCount == savedInstanceCounter;
                bool teamOk = team.TeamSize == savedTeamSize;
                bool hpOk = playerData != null && playerData.CurHp == savedHp;
                bool epOk = playerData != null && playerData.CurEp == savedEp;
                ok &= regOk && cntOk && teamOk && hpOk && epOk;
                invariants = $"reg={(regOk ? "ok" : $"{save.createdCharacter.Count}/{savedRegistryCount}")}," +
                             $"cnt={(cntOk ? "ok" : $"{save.createdInstanceCount}/{savedInstanceCounter}")}," +
                             $"team={(teamOk ? "ok" : $"{team.TeamSize}/{savedTeamSize}")}," +
                             $"hp={(hpOk ? "ok" : $"{playerData?.CurHp}/{savedHp}")}," +
                             $"ep={(epOk ? "ok" : $"{playerData?.CurEp}/{savedEp}")}";
            }
        }
        catch (Exception e)
        {
            ok = false;
            invariants = "error:" + e.GetBaseException().Message;
        }
        finally
        {
            Guid finishedEncounter = exitingEncounter;
            string finishedReason = exitReason;
            exiting = false;
            exitingEncounter = Guid.Empty;
            SetProbeSuppressed(false);
            RestoreRoamingBgm();
            log?.LogInfo($"MIRROR EXIT ok={ok} invariants={invariants} reason={finishedReason}");

            // Stage 4 + v24: apply r4 rewards/despawn ONLY on outcome:Win, and HP/EP writeback on BOTH
            // outcome:Win and outcome:Lose, immediately after returning cleanly to roaming mode (Guarded == false).
            string finishedTerminalSnap = lastTerminalSnapshotJson;
            lastTerminalSnapshotJson = null;
            if (ok && finishedEncounter != Guid.Empty &&
                RoamingManager.HasInstance && RoamingManager.IsRoamingMode)
            {
                if (string.Equals(finishedReason, "outcome:Win", StringComparison.Ordinal))
                {
                    bool deferred = true;
                    if (lastCompletedEncounter == finishedEncounter && !string.IsNullOrEmpty(lastCompletedRewards))
                    {
                        var syncResult = MirrorRewardSync.TryApply(finishedEncounter, lastCompletedRewards, log, finishedTerminalSnap, finishedReason, skipSkillExpLog: replayedLiveSkillExpLog);
                        deferred = syncResult == MirrorRewardSyncOutcome.Deferred;
                    }
                    if (deferred)
                    {
                        pendingWinEncounter = finishedEncounter;
                        pendingWinSnapshot = finishedTerminalSnap;
                        pendingWinReason = finishedReason;
                        pendingWinUntil = Environment.TickCount64 + PendingRewardWindowMs;
                    }
                    else
                    {
                        pendingWinEncounter = Guid.Empty;
                        pendingWinSnapshot = null;
                        pendingWinReason = null;
                    }
                }
                else if (string.Equals(finishedReason, "outcome:Lose", StringComparison.Ordinal))
                {
                    pendingWinEncounter = Guid.Empty;
                    pendingWinSnapshot = null;
                    pendingWinReason = null;
                    MirrorRewardSync.TryApplyVitalsOnly(finishedEncounter, finishedTerminalSnap, finishedReason, log);
                }
                else
                {
                    pendingWinEncounter = Guid.Empty;
                    pendingWinSnapshot = null;
                    pendingWinReason = null;
                }
            }
            else
            {
                pendingWinEncounter = Guid.Empty;
                pendingWinSnapshot = null;
                pendingWinReason = null;
            }
        }
    }

    private static void ForceCleanup(string reason)
    {
        try
        {
            var manager = LiveManager();
            LockMirrorInput(manager);
            if (manager)
            {
                foreach (var kv in mirrorActors)
                    RemoveMirrorActor(manager, kv.Value);
                for (int i = 0; i < dyingActors.Count; i++)
                    RemoveMirrorActor(manager, dyingActors[i]);
            }
            mirrorActors.Clear();
            dyingActorLookup.Clear();
            dyingActors.Clear();
            tracker.Reset();
            presentation.Reset();
            initialActorsSpawned = false;
            if (manager)
            {
                try { manager.LeaveBattleImmediately(); } catch { }
            }
            if (GameManager.Instance != null && (!RoamingManager.HasInstance || !RoamingManager.IsRoamingMode))
            {
                try { GameManager.Instance.SwitchInstantBattle(false, false, false); } catch { }
            }
        }
        finally
        {
            RestoreTimeScale();
            ResetMirrorCameraAndScreen();
            DismissMirrorResultBanner();
            delayedExit.Reset();
            presentation.Reset();
            optimisticMove.Reset();
            exiting = false;
            exitingEncounter = Guid.Empty;
            pendingWinEncounter = Guid.Empty;
            pendingWinSnapshot = null;
            pendingWinReason = null;
            lastTerminalSnapshotJson = null;
            SetProbeSuppressed(false);
            RestoreRoamingBgm();
            log?.LogInfo($"MIRROR EXIT ok=false invariants=aborted reason={reason}");
        }
    }

    private static void SpawnAllKnownActors(BattleManager manager)
    {
        var snap = tracker.LatestSnapshot;
        if (snap == null) return;
        for (int i = 0; i < snap.Actors.Count; i++)
        {
            var a = snap.Actors[i];
            if (!a.Alive || mirrorActors.ContainsKey(a.InstanceId)) continue;
            SpawnMirrorActor(manager, a);
        }
        UpdateTurnFocus(snap.Turn);
    }

    private static void EnqueueDiffToPresentation(BattleManager manager, MirrorDiff diff)
    {
        for (int i = 0; i < diff.Added.Count; i++)
            SpawnMirrorActor(manager, diff.Added[i]);

        // v28: Replay 1:1 relayed native BattleView / EffectManager / ActorView presentation events directly.
        if (diff.FxEvents.Count > 0)
        {
            for (int i = 0; i < diff.FxEvents.Count; i++)
                ReplayNativeFx(diff.FxEvents[i]);
        }

        presentation.EnqueueDiff(diff, id =>
            mirrorActors.TryGetValue(id, out var actor) && actor != null
                ? (actor.actorPositionInt.x, actor.actorPositionInt.y)
                : ((int, int)?)null,
            hasNativeFx: tracker.HasNativeFx);

        if (diff.ShouldLogSync)
            log?.LogInfo($"MIRROR SYNC rev={tracker.Revision} actors={diff.AliveCount} turn={(diff.NewTurn.HasValue ? diff.NewTurn.Value.ToString() : "none")} fx={diff.FxEvents.Count} queued={presentation.Count}");
    }

    private static bool TryGetVisualActor(int id, out BattleActor actor)
    {
        if (mirrorActors.TryGetValue(id, out actor) && actor != null) return true;
        if (dyingActorLookup.TryGetValue(id, out actor) && actor != null) return true;
        actor = null;
        return false;
    }

    private static Color UnpackColor(int rgba) => new Color(
        ((rgba >> 24) & 0xFF) / 255f,
        ((rgba >> 16) & 0xFF) / 255f,
        ((rgba >> 8) & 0xFF) / 255f,
        (rgba & 0xFF) / 255f);

    private static void ReplayNativeFx(MirrorFxEvent ev)
    {
        if (replayingFx) return;
        replayingFx = true;
        try
        {
            var bv = BattleView.Instance;
            switch (ev.Kind)
            {
                case MirrorFxKind.Text:
                    if (bv != null && TryGetVisualActor(ev.ActorId, out var txtActor))
                    {
                        if (ev.IsInstantKill)
                            bv.StartCoroutine(bv.CreateInstantKillTextOnActor(txtActor, ev.PosOffset, 0f));
                        else
                            bv.StartCoroutine(bv.CreateBattleTextOnActor(txtActor, ev.PosOffset, ev.Text, UnpackColor(ev.ColorRgba), ev.SizeRate, 0f, ev.ShowMegaBlow));
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.KungfuBanner:
                    if (bv != null && TryGetVisualActor(ev.ActorId, out var kfActor) && kfActor.actorView != null)
                    {
                        if (ev.IsSpBanner)
                            bv.StartCoroutine(bv.CreateSpKungfuName(kfActor.actorView, ev.Text, 0f));
                        else
                            bv.StartCoroutine(bv.CreateKungfuName(kfActor.actorView, ev.Text, UnpackColor(ev.ColorRgba), ev.SubText ?? "", 0f));
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.Vfx:
                    if (bv != null && !string.IsNullOrEmpty(ev.Text))
                    {
                        bv.StartCoroutine(bv.CreateEffect(ev.Text, new Vector3Int(ev.X, ev.Y, 0), null, 0f, ev.HasHit, (TileDirection)ev.Dir, null));
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.Anim:
                    if (TryGetVisualActor(ev.ActorId, out var animActor) && animActor.actorView != null)
                    {
                        var dir = (TileDirection)ev.Dir;
                        animActor.actorDir = dir;
                        animActor.actorView.Turn(dir);
                        animActor.actorView.PlayAttackAnimWithCallBack(ev.Text, null);
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.HitFlash:
                    if (TryGetVisualActor(ev.ActorId, out var hitActor) && hitActor.actorView != null)
                    {
                        hitActor.actorView.HitEffect();
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.Dodge:
                    if (TryGetVisualActor(ev.ActorId, out var dodgeActor) && dodgeActor.actorView != null)
                    {
                        dodgeActor.actorView.DodgeFriendInBattle((TileDirection)ev.Dir);
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.Knockout:
                    fxReplayedCount++;
                    presentation.NotifyKnockoutFx(Environment.TickCount64);
                    PlayMirrorKnockout("fx:Knockout");
                    break;

                case MirrorFxKind.CameraShake:
                    if (CameraShaker.instance != null)
                    {
                        CameraShaker.instance.Shake(ev.ShakeDuration, ev.ShakeStrength);
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.CameraFocus:
                {
                    var focuser = CameraFocuser.Instance ?? CameraFocuser.instance;
                    if (focuser != null)
                    {
                        focuser.SetFocus(ev.IsCameraFocus, ev.FocusSize, ev.FocusSpeed);
                        cameraFocusedByMirror = ev.IsCameraFocus;
                        fxReplayedCount++;
                    }
                    break;
                }

                case MirrorFxKind.ScreenDarker:
                    if (ScreenDarker.HasInstance() && ScreenDarker.Instance != null)
                    {
                        if (ev.ShowScreenDarker)
                        {
                            ScreenDarker.Instance.Show(ev.ScreenDarkerTime, null);
                            screenDarkenedByMirror = true;
                        }
                        else
                        {
                            ScreenDarker.Instance.Hide(ev.ScreenDarkerTime, null);
                            screenDarkenedByMirror = false;
                        }
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.Sfx:
                    if (!string.IsNullOrEmpty(ev.Text) &&
                        !MirrorFxEvent.IsSuppressedSfxClip(ev.Text) &&
                        GlobalAudioManager.Instance != null)
                    {
                        long sfxNow = Environment.TickCount64;
                        if (!string.Equals(ev.Text, lastReplayedSfxClip, StringComparison.Ordinal) || sfxNow - lastReplayedSfxTick >= 80)
                        {
                            lastReplayedSfxClip = ev.Text;
                            lastReplayedSfxTick = sfxNow;
                            GlobalAudioManager.Instance.PlaySfx(ev.Text, ev.SfxOneShot, ev.SfxStopAll, ev.SfxVolume);
                            fxReplayedCount++;
                        }
                    }
                    break;

                case MirrorFxKind.SpecialVfx:
                    if (global::EffectManager.Instance != null)
                    {
                        global::EffectManager.Instance.PlaySpecial(new Vector3Int(ev.X, ev.Y, 0));
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.SimpleAnim:
                    if (TryGetVisualActor(ev.ActorId, out var simpleActor) && simpleActor.actorView != null)
                    {
                        simpleActor.actorView.PlaySimpleAnim((ActorViewElemenetAdapator.SimpleAnimType)ev.SimpleAnimType, ev.SimpleAnimDuration);
                        fxReplayedCount++;
                    }
                    break;

                case MirrorFxKind.Log:
                    if (!string.IsNullOrEmpty(ev.Text) &&
                        MirrorFxEvent.IsToastNotificationLog(ev.Text) &&
                        LogDisplayer.HasInstance() && LogDisplayer.Instance != null)
                    {
                        LogDisplayer.Instance.ShowLeftLog(ev.Text);
                        if (ev.Text.IndexOf("EXP", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ev.Text.IndexOf("经验", StringComparison.Ordinal) >= 0)
                            replayedLiveSkillExpLog = true;
                        fxReplayedCount++;
                    }
                    break;
            }
        }
        catch { }
        finally { replayingFx = false; }
    }

    private static void PumpPresentationQueue(BattleManager manager, long nowTick)
    {
        int guard = 0;
        while (guard++ < 12 && presentation.TryDequeueReady(nowTick, out var step))
        {
            switch (step.Kind)
            {
                case MirrorPresentationStepKind.Move:
                    if (step.MovedActor is { } moved &&
                        !optimisticMove.ShouldSkipConfirmMove(moved.InstanceId, moved.X, moved.Y, nowTick) &&
                        mirrorActors.TryGetValue(moved.InstanceId, out var moveActor) && moveActor != null)
                        MoveMirrorActorSmooth(manager, moveActor, new Vector3Int(moved.X, moved.Y, moveActor.actorPositionInt.z));
                    break;

                case MirrorPresentationStepKind.Cast:
                    if (!tracker.HasNativeFx && step.CastEvent is { } cast)
                        PlayMirrorCastVisual(cast);
                    break;

                case MirrorPresentationStepKind.Hit:
                    PlayMirrorHitStep(manager, step);
                    break;

                case MirrorPresentationStepKind.TurnFocus:
                    UpdateTurnFocus(step.NewTurn);
                    break;

                case MirrorPresentationStepKind.Knockout:
                    PlayMirrorKnockout(step.OutcomeReason);
                    break;

                case MirrorPresentationStepKind.ResultBanner:
                    ShowMirrorResultBanner(step.OutcomeReason);
                    delayedExit.Begin(step.OutcomeReason, nowTick, MirrorDelayedExit.ResultFallbackTimeoutMs);
                    return;
            }
            if (step.DurationMs > 0) break;
        }
    }

    private static void PlayMirrorHitStep(BattleManager manager, MirrorPresentationStep step)
    {
        // Only run synthetic hit popups if the peer did not supply 1:1 native relayed BattleView fx events.
        if (!tracker.HasNativeFx)
        {
            var shownTargets = new HashSet<int>();
            for (int i = 0; i < step.Hits.Count; i++)
            {
                var hit = step.Hits[i];
                if (mirrorActors.TryGetValue(hit.TargetId, out var victim) && victim != null)
                {
                    shownTargets.Add(hit.TargetId);
                    PlayMirrorHitVisual(victim, hit.Damage, hit.Flags);
                }
            }
            for (int i = 0; i < step.Damaged.Count; i++)
            {
                var (victimId, dmg) = step.Damaged[i];
                if (dmg > 0 && !shownTargets.Contains(victimId) &&
                    mirrorActors.TryGetValue(victimId, out var victim) && victim != null)
                    PlayMirrorHitVisual(victim, dmg, 0);
            }
        }

        for (int i = 0; i < step.StatsChanged.Count; i++)
        {
            var a = step.StatsChanged[i];
            if (mirrorActors.TryGetValue(a.InstanceId, out var actor) && actor != null)
                ApplyStats(actor, a);
        }

        for (int i = 0; i < step.Died.Count; i++)
        {
            var a = step.Died[i];
            if (mirrorActors.TryGetValue(a.InstanceId, out var actor))
            {
                mirrorActors.Remove(a.InstanceId);
                if (actor != null)
                {
                    dyingActorLookup[a.InstanceId] = actor;
                    ApplyStats(actor, a);
                    bool playedDeathAnim = false;
                    try
                    {
                        var bv = BattleView.Instance;
                        if (bv != null && actor.actorView != null)
                        {
                            bv.StartCoroutine(actor.actorView.ElimateWithPerformCorotine(null));
                            dyingActors.Add(actor);
                            playedDeathAnim = true;
                        }
                    }
                    catch { }
                    if (!playedDeathAnim)
                        RemoveMirrorActor(manager, actor);
                }
            }
        }

        for (int i = 0; i < step.Removed.Count; i++)
        {
            int id = step.Removed[i];
            if (mirrorActors.TryGetValue(id, out var actor))
            {
                RemoveMirrorActor(manager, actor);
                mirrorActors.Remove(id);
            }
        }
    }

    private static void PlayMirrorCastVisual(MirrorCastEvent cast)
    {
        try
        {
            if (!mirrorActors.TryGetValue(cast.AttackerId, out var attacker) || attacker == null || attacker.actorView == null)
                return;
            var delta = new Vector3Int(cast.TargetX - attacker.actorPositionInt.x, cast.TargetY - attacker.actorPositionInt.y, 0);
            var dir = attacker.actorDir;
            if (delta.x != 0 || delta.y != 0)
            {
                dir = GameUtil.Vector3IntToDirection(delta, false);
                attacker.actorDir = dir;
                attacker.actorView.Turn(dir);
            }

            string animName = "attack";
            string skillDisplayName = null;
            string preEffectAnim = null;
            string effectAnim = null;
            float effectDelay = 0f;
            bool isBasic = false;

            try
            {
                var kfData = BaseDataClass.GetGameData<GameData.KungfuDataScriptObject>()?.GetData(cast.SkillId);
                if (kfData != null)
                {
                    if (!string.IsNullOrEmpty(kfData.AnimClipName)) animName = kfData.AnimClipName;
                    isBasic = kfData.IsBasicAttack;
                    skillDisplayName = kfData.UName;
                }
                KungfuInstance ownedKf = attacker.info?.characterInstance?.GetKungfuById(cast.SkillId);
                GameData.KungfuLevelData lvlData = ownedKf?.LevelTemplete;
                if (lvlData == null)
                {
                    var probeKf = new KungfuInstance(cast.SkillId, 1);
                    lvlData = probeKf.LevelTemplete;
                }
                if (lvlData != null)
                {
                    preEffectAnim = lvlData.PreEffectAnim;
                    effectAnim = lvlData.EffectAnim;
                    effectDelay = Math.Clamp(lvlData.EffectDelayIgnorePreEffect, 0f, 0.5f);
                }
            }
            catch { }

            attacker.actorView.PlayAttackAnimWithCallBack(animName, null);

            var bv = BattleView.Instance;
            if (bv != null)
            {
                if (!isBasic && !string.IsNullOrEmpty(skillDisplayName))
                {
                    try { bv.StartCoroutine(bv.CreateKungfuName(attacker.actorView, skillDisplayName, bv.outerForceColor, "", 0f)); }
                    catch { }
                }
                if (!string.IsNullOrEmpty(preEffectAnim))
                {
                    try { bv.StartCoroutine(bv.CreateEffect(preEffectAnim, attacker.actorPositionInt, null, 0f, false, dir, null)); }
                    catch { }
                }
                if (!string.IsNullOrEmpty(effectAnim))
                {
                    var targetPos = new Vector3Int(cast.TargetX, cast.TargetY, attacker.actorPositionInt.z);
                    try { bv.StartCoroutine(bv.CreateEffect(effectAnim, targetPos, null, effectDelay, true, dir, null)); }
                    catch { }
                }
            }
        }
        catch (Exception e)
        {
            log?.LogWarning($"MIRROR CAST VISUAL skipped seq={cast.Seq} skill={cast.SkillId}: {e.GetBaseException().Message}");
        }
    }

    private static void PlayMirrorHitVisual(BattleActor victim, int damage, int flags = 0)
    {
        bool isCrit = (flags & MirrorHitFlags.Crit) != 0;
        bool isBack = (flags & MirrorHitFlags.Back) != 0;
        bool isSide = (flags & MirrorHitFlags.Side) != 0;
        bool isDodge = (flags & MirrorHitFlags.Dodge) != 0;
        bool isBlock = (flags & MirrorHitFlags.Block) != 0;

        if (isDodge)
        {
            try { victim.actorView?.DodgeFriendInBattle(victim.actorDir); } catch { }
            try
            {
                var bv = BattleView.Instance;
                if (bv != null)
                    bv.StartCoroutine(bv.CreateBattleTextOnActor(victim, 0.2f, "Dodge", new Color(0.55f, 0.92f, 1f, 1f), 1.05f, 0f, false));
            }
            catch { }
            return;
        }

        try { victim.actorView?.HitEffect(); } catch { }

        try
        {
            var bv = BattleView.Instance;
            if (bv == null) return;
            if (damage > 0)
            {
                var reason = isCrit ? BattleDamageReason.Crit : isBlock ? BattleDamageReason.Parry : BattleDamageReason.Normal;
                string styled = null;
                try { styled = bv.DamageTextStylize(damage, reason); } catch { }
                if (string.IsNullOrEmpty(styled)) styled = "-" + damage;
                Color textColor = isCrit
                    ? new Color(1f, 0.78f, 0.2f, 1f)
                    : isBlock ? new Color(0.75f, 0.85f, 1f, 1f) : Color.white;
                float sizeRate = isCrit ? 1.35f : 1.0f;
                bv.StartCoroutine(bv.CreateBattleTextOnActor(victim, 0f, styled, textColor, sizeRate, 0f, isCrit));
            }

            string badge = null;
            Color badgeColor = new Color(1f, 0.85f, 0.35f, 1f);
            if (isBack) badge = isCrit ? "Back Crit" : "Back";
            else if (isSide) badge = isCrit ? "Side Crit" : "Side";
            else if (isCrit) badge = "Crit";
            else if (isBlock) { badge = "Block"; badgeColor = new Color(0.75f, 0.85f, 1f, 1f); }

            if (!string.IsNullOrEmpty(badge))
                bv.StartCoroutine(bv.CreateBattleTextOnActor(victim, 0.55f, badge, badgeColor, 0.9f, 0.04f, false));
        }
        catch { }
    }

    private static void MoveMirrorActorSmooth(BattleManager manager, BattleActor actor, Vector3Int target)
    {
        var from = actor.actorPositionInt;
        int dist = Math.Abs(target.x - from.x) + Math.Abs(target.y - from.y);
        var dir = dist > 0 ? GameUtil.Vector3IntToDirection(target - from, false) : actor.actorDir;
        if (dist == 0 || dist > 12 || actor.actorView == null)
        {
            manager.MoveActorImmediate(actor, target, dir);
            return;
        }
        try
        {
            var path = BuildWalkPath(from, target);
            actor.actorPositionInt = target;
            actor.actorDir = dir;
            actor.actorView.MoveByPath(path, null, null);
        }
        catch
        {
            manager.MoveActorImmediate(actor, target, dir);
        }
    }

    private static Il2CppSystem.Collections.Generic.List<Vector3Int> BuildWalkPath(Vector3Int from, Vector3Int to)
    {
        var path = new Il2CppSystem.Collections.Generic.List<Vector3Int>();
        var map = MapManager.HasInstance ? MapManager.Instance : null;
        int x = from.x, y = from.y, z = from.z;
        int guard = 0;
        while ((x != to.x || y != to.y) && guard++ < 24)
        {
            int dx = to.x - x;
            int dy = to.y - y;
            bool preferX = Math.Abs(dx) >= Math.Abs(dy);
            var stepX = dx != 0 ? new Vector3Int(x + Math.Sign(dx), y, z) : new Vector3Int(x, y, z);
            var stepY = dy != 0 ? new Vector3Int(x, y + Math.Sign(dy), z) : new Vector3Int(x, y, z);
            if (dx != 0 && dy != 0 && map != null)
            {
                bool xBlocked = false, yBlocked = false;
                try { xBlocked = map.IsBlock(stepX); yBlocked = map.IsBlock(stepY); } catch { }
                if (preferX && xBlocked && !yBlocked) preferX = false;
                else if (!preferX && yBlocked && !xBlocked) preferX = true;
            }
            if (preferX && dx != 0) x += Math.Sign(dx);
            else y += Math.Sign(dy);
            path.Add(new Vector3Int(x, y, z));
        }
        return path;
    }

    private static void SpawnMirrorActor(BattleManager manager, MirrorActorState a)
    {
        if (mirrorActors.ContainsKey(a.InstanceId)) return;
        var chars = GameCharacterManager.Instance;
        var detached = chars.CreateCharacter(a.TemplateId, -1, false, -1, -1);
        if (detached == null)
            throw new InvalidOperationException("CreateCharacter returned null for template " + a.TemplateId);

        // Stage 2: populate Join's mirror actor (-1) with Join's real skills/gear/stats so BattleUI shows real skills, EP costs & ranges.
        if (a.InstanceId == -1)
        {
            try
            {
                string localLoadout = WildLoadoutCapture.Local();
                if (!string.IsNullOrEmpty(localLoadout))
                    StarterProjection.TryPrepareWild(detached, localLoadout);
            }
            catch (Exception e)
            {
                log?.LogWarning("MIRROR ERROR stage=join-loadout reason=" + e.GetBaseException().Message);
            }
        }

        var team = (uint)a.Team <= 3 ? (BattleTeamEnum)a.Team : BattleTeamEnum.Neutral;
        var info = new BattleActorCreateInfo
        {
            characterInstance = detached,
            battleTeamEnum = team,
            pos = new Vector3Int(a.X, a.Y, 0),
            dir = default,
            hasJumpInAnim = false
        };
        var actor = manager.CreateBattleActor(info, true);
        if (actor == null)
            throw new InvalidOperationException("CreateBattleActor returned null for actor " + a.InstanceId);

        actor.IsInBattle = true;
        try { actor.actorView?.role?.UpdateSpeed("Battle", BattleView.CONST_ROLE_MOVE_SPEED); } catch { }
        if (a.InstanceId == -1)
            actor.isAI = false;

        var one = new Il2CppSystem.Decimal(1);
        if (actor.battleActorProp != null)
        {
            actor.battleActorProp.SetTempProp("是战场召唤物", one);
            actor.battleActorProp.SetTempProp("战场召唤物死伤不影响本体", one);
        }
        ApplyStats(actor, a);
        mirrorActors[a.InstanceId] = actor;
    }

    private static void ApplyStats(BattleActor actor, MirrorActorState a)
    {
        int hpMax = Math.Max(1, a.HpMax);
        int hp = Math.Clamp(a.Hp, 0, hpMax);
        int epMax = Math.Max(1, a.EpMax);
        int ep = Math.Clamp(a.Ep, 0, epMax);
        if (actor.battleActorProp != null)
        {
            actor.battleActorProp.SetProp(BattleActor.BattleActorPropTypes.HpMax, hpMax);
            actor.battleActorProp.SetProp(BattleActor.BattleActorPropTypes.Hp, hp);
            actor.battleActorProp.SetProp(BattleActor.BattleActorPropTypes.EpMax, epMax);
            actor.battleActorProp.SetProp(BattleActor.BattleActorPropTypes.Ep, ep);
        }
        var view = actor.actorView;
        if (view != null)
        {
            view.HpBarValueChange((float)hp / hpMax, true);
            view.EpBarValueChange((float)ep / epMax, true);
        }
    }

    private static void RemoveMirrorActor(BattleManager manager, BattleActor actor)
    {
        if (actor == null) return;
        try
        {
            if (actor.actorView != null)
                actor.actorView.Show(false);
        }
        catch { }
        try
        {
            if (manager != null)
                manager.RemoveActorImmediate(actor);
        }
        catch { }
    }

    private static void UpdateTurnFocus(int? turnId)
    {
        BattleActor focus = null;
        foreach (var kv in mirrorActors)
        {
            bool isTurn = turnId.HasValue && kv.Key == turnId.Value;
            if (isTurn) focus = kv.Value;
            try { kv.Value?.actorView?.SetOnTarget(isTurn); } catch { }
        }
        if (focus == null)
        {
            foreach (var kv in mirrorActors)
            {
                if (kv.Key > 0 && kv.Value != null && kv.Value.battleTeam == BattleTeamEnum.Player)
                {
                    focus = kv.Value;
                    break;
                }
            }
        }
        if (focus == null && mirrorActors.Count > 0)
            focus = mirrorActors.Values.FirstOrDefault(v => v != null);

        if (focus != null && CameraFollowTarget.Instance != null && focus.actorView != null && focus.actorView.transform != null)
        {
            try { CameraFollowTarget.Instance.SetCameraFollowTargetInBattle(focus.actorView.transform); } catch { }
        }
    }

    private static bool TryFindHostActorId(BattleActor target, out int hostId)
    {
        hostId = 0;
        if (target == null) return false;
        IntPtr ptr = target.Pointer;
        foreach (var kv in mirrorActors)
        {
            if (kv.Value != null && kv.Value.Pointer == ptr)
            {
                hostId = kv.Key;
                return true;
            }
        }
        return false;
    }

    private static IntPtr GetJoinActorPointer() =>
        mirrorActors.TryGetValue(-1, out var a) && a != null ? a.Pointer : IntPtr.Zero;

    // ---- Harmony Patches ----

    private static bool PrefixApplyInstantBattleData(BattleManager __instance, bool isDuel)
    {
        if (!MirrorActive) return true;
        try
        {
            InitializeMirrorBattleManager(__instance);
        }
        catch (Exception e)
        {
            log?.LogError("MIRROR ERROR stage=apply-instant-data reason=" + e.GetBaseException().Message);
            failedEncounter = tracker.Encounter;
            ForceCleanup("apply-data-error");
        }
        return false;
    }

    private static void PostfixBattleStart(BattleManager __instance)
    {
        if (!MirrorActive || __instance == null) return;
        try
        {
            SpawnAllKnownActors(__instance);
            initialActorsSpawned = true;
        }
        catch (Exception e)
        {
            log?.LogError("MIRROR ERROR stage=battle-start reason=" + e.GetBaseException().Message);
            failedEncounter = tracker.Encounter;
            ExitMirror("battle-start-error");
        }
    }

    private static void InitializeMirrorBattleManager(BattleManager m)
    {
        BattleManager.curBattleMode = BattleMode.Instant;
        BattleManager.isStoryBattle = false;
        BattleManager.isFriendlyDuel = false;
        ResetNativeBattleResultState();
        m.battleMapId = MapManager.HasInstance ? MapManager.Instance.GetCurMapID() : WildEncounter.LostForestRoamingMap;
        m.isBattleFinished = false;
        m.isNoPlayer = false;
        BattleManager.couldRetreatInInstantBattle = false;

        m.battleActorsOnField ??= new Il2CppSystem.Collections.Generic.List<BattleActorCreateInfo>();
        m.battleActorsOnField.Clear();
        m.deadActors ??= new Il2CppSystem.Collections.Generic.List<BattleActor>();
        m.deadActors.Clear();
        m.escapedActors ??= new Il2CppSystem.Collections.Generic.List<BattleActor>();
        m.escapedActors.Clear();
        m.playerTeamCharacters ??= new Il2CppSystem.Collections.Generic.List<GameCharacterInstance>();
        m.playerTeamCharacters.Clear();
        m.victroyConditions ??= new Il2CppSystem.Collections.Generic.List<BattleFinishCondition>();
        m.victroyConditions.Clear();
        m.loseConditions ??= new Il2CppSystem.Collections.Generic.List<BattleFinishCondition>();
        m.loseConditions.Clear();
        m.customVictroyConditions ??= new Il2CppSystem.Collections.Generic.List<BattleFinishCondition>();
        m.customVictroyConditions.Clear();
        m.customLoseCondition ??= new Il2CppSystem.Collections.Generic.List<BattleFinishCondition>();
        m.customLoseCondition.Clear();
        BattleManager.cachedActorGoNeedDestroy ??= new Il2CppSystem.Collections.Generic.List<GameObject>();
        m.additionalActionDatas ??= new Il2CppSystem.Collections.Generic.List<BattleManager.AdditionalActionData>();
        m.potentialCounterActors ??= new Il2CppSystem.Collections.Generic.List<BattleActor>();
        m.oneTimeDamageGuard ??= new Il2CppSystem.Collections.Generic.List<BattleManager.DamageGuard>();
        BattleManager.offendedCharacterBeforeBattle ??= new Il2CppSystem.Collections.Generic.List<GameCharacterInstance>();
        BattleManager.offendedFactionBeforeBattle ??= new Il2CppSystem.Collections.Generic.List<FactionInstance>();

        m.instantBattleZone ??= new Il2CppSystem.Collections.Generic.HashSet<Vector3Int>();
        m.instantBattleZone.Clear();
        var snap = tracker.LatestSnapshot;
        int cx = snap != null ? snap.CenterX : 0;
        int cy = snap != null ? snap.CenterY : 0;
        for (int dx = -ZoneHalfExtent; dx <= ZoneHalfExtent; dx++)
            for (int dy = -ZoneHalfExtent; dy <= ZoneHalfExtent; dy++)
                m.instantBattleZone.Add(new Vector3Int(cx + dx, cy + dy, 0));

        m.instantBattleRetreatPoses ??= new Il2CppSystem.Collections.Generic.HashSet<Vector3Int>();
        m.instantBattleRetreatPoses.Clear();
        BattleManager.instantBattleOffendedFaction ??= new Il2CppSystem.Collections.Generic.HashSet<GameData.FactionData>();
        BattleManager.instantBattleOffendedFaction.Clear();
        m.newAlertZoneThisTurn ??= new Il2CppSystem.Collections.Generic.HashSet<Vector3Int>();
        m.newInBattleActorThisTurn ??= new Il2CppSystem.Collections.Generic.HashSet<BattleActor>();
        m.battleActorsDamagedByAllie ??= new Il2CppSystem.Collections.Generic.HashSet<BattleActor>();
        m.battleActorsDamagedAfterThisAction ??= new Il2CppSystem.Collections.Generic.HashSet<BattleActor>();
        m.newJoinEnemyOrAllieActorThisTurn ??= new Il2CppSystem.Collections.Generic.HashSet<BattleActor>();
        m.newOffendChangeActorThisTurn ??= new Il2CppSystem.Collections.Generic.HashSet<BattleActor>();

        m.m_CachedCharacterToActorDict ??= new Il2CppSystem.Collections.Generic.Dictionary<GameCharacterInstance, BattleActor>();
        m.m_CachedCharacterToActorDict.Clear();

        m.InitBattleTeam();
    }

    private static bool PrefixFreezeWhenMirror() => !MirrorActive;

    private static bool PrefixFreezeZoneExtend(ref ActorInBattleReactEvent __result)
    {
        if (!MirrorActive) return true;
        __result = null;
        return false;
    }

    private static bool PrefixBattleControlUpdate()
    {
        if (!MirrorActive) return true;
        if (!turnUnlocked) return false;
        // v41: Native direct-click Normal Attack — when no skill is selected (Moving / BehaviourSelecting),
        // clicking directly on an adjacent/in-range living enemy dispatches the offered basic attack (e.g. 40000).
        if (TryHandleDirectBasicAttackClick())
            return false;
        return true;
    }

    private static bool TryHandleDirectBasicAttackClick()
    {
        try
        {
            if (!Input.GetMouseButtonDown(0)) return false;
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es != null && es.IsPointerOverGameObject()) return false;

            var control = BattleControl.instance;
            var manager = LiveManager();
            if (control == null || manager == null) return false;
            if (control.cachedSelectedKungfu != null) return false;
            if (control.actorControlState != BattleControl.ActorControlState.Moving &&
                control.actorControlState != BattleControl.ActorControlState.BehaviourSelecting)
                return false;

            var tile = control.GetTilePosition(Input.mousePosition);
            var foe = manager.GetActorOnTile(tile);
            if (foe == null || !foe.IsAlive || foe.battleTeam != BattleTeamEnum.Enemy) return false;
            if (!TryFindHostActorId(foe, out int hostEnemyId)) return false;

            var basicIds = new List<int>(4);
            try
            {
                if (mirrorActors.TryGetValue(-1, out var joinActor) && joinActor != null)
                {
                    var basics = joinActor.GetAllBasicAttacks();
                    if (basics != null && basics.Count <= 16)
                    {
                        for (int i = 0; i < basics.Count; i++)
                            if (basics[i] != null && basics[i].TempleteUid > 0)
                                basicIds.Add(basics[i].TempleteUid);
                    }
                }
            }
            catch { }

            if (MirrorInputMapper.ResolveDirectBasicAttack(hostEnemyId, unlockedOptions, basicIds, out var cmd, out _))
            {
                FaceJoinActorVisual(tile);
                SubmitMirrorCommand(manager, cmd);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool PrefixCouldInteractive(ref bool __result)
    {
        if (!MirrorActive) return true;
        var joinPtr = GetJoinActorPointer();
        var activePtr = LiveManager()?.ActorInAction?.Pointer ?? IntPtr.Zero;
        __result = turnUnlocked && joinPtr != IntPtr.Zero && activePtr == joinPtr;
        return false;
    }

    private static bool PrefixMoveActiveActorTo(BattleManager __instance, Vector3Int __0)
    {
        if (!MirrorActive) return true;
        if (!turnUnlocked)
        {
            log?.LogWarning($"MIRROR INPUT REJECTED cmd=move:{__0.x}:{__0.y} reason=turn-locked");
            return false;
        }
        if (MirrorInputMapper.ResolveMove(__0.x, __0.y, unlockedOptions, out var cmd, out var reason))
        {
            StartOptimisticMoveVisual(__instance, __0);
            SubmitMirrorCommand(__instance, cmd);
        }
        else
            log?.LogWarning($"MIRROR INPUT REJECTED cmd={cmd} reason={reason}");
        return false;
    }

    private static void StartOptimisticMoveVisual(BattleManager manager, Vector3Int targetPos)
    {
        try
        {
            if (manager != null && mirrorActors.TryGetValue(-1, out var joinActor) && joinActor != null)
            {
                optimisticMove.Begin(targetPos.x, targetPos.y, Environment.TickCount64);
                MoveMirrorActorSmooth(manager, joinActor, new Vector3Int(targetPos.x, targetPos.y, joinActor.actorPositionInt.z));
            }
        }
        catch { }
    }

    private static void FaceJoinActorVisual(Vector3Int targetPos)
    {
        try
        {
            if (mirrorActors.TryGetValue(-1, out var joinActor) && joinActor?.actorView != null)
            {
                var delta = targetPos - joinActor.actorPositionInt;
                if (delta.x != 0 || delta.y != 0)
                {
                    var dir = GameUtil.Vector3IntToDirection(delta, false);
                    joinActor.actorDir = dir;
                    joinActor.actorView.Turn(dir);
                }
            }
        }
        catch { }
    }

    private static bool PrefixCastActionForActiveActor(BattleManager __instance, KungfuActionCastData __0)
    {
        if (!MirrorActive) return true;
        if (!turnUnlocked || __0 == null)
        {
            log?.LogWarning("MIRROR INPUT REJECTED cmd=cast reason=turn-locked-or-null");
            return false;
        }
        if (__0.kungfuInstance == null)
        {
            if (MirrorInputMapper.ResolveRest(unlockedOptions, out var restCmd, out var restReason))
                SubmitMirrorCommand(__instance, restCmd);
            else
                log?.LogWarning($"MIRROR INPUT REJECTED cmd={restCmd} reason={restReason}");
            return false;
        }
        var foe = __instance.GetActorOnTile(__0.pos);
        if (foe == null || foe.battleTeam != BattleTeamEnum.Enemy || !TryFindHostActorId(foe, out int hostEnemyId))
        {
            log?.LogWarning($"MIRROR INPUT REJECTED cmd=attack:?:{__0.kungfuInstance.TempleteUid} reason=no-mirror-enemy-at-({__0.pos.x},{__0.pos.y})");
            return false;
        }
        if (MirrorInputMapper.ResolveAttack(hostEnemyId, __0.kungfuInstance.TempleteUid, unlockedOptions, out var cmd, out var reason))
        {
            FaceJoinActorVisual(__0.pos);
            SubmitMirrorCommand(__instance, cmd);
        }
        else
            log?.LogWarning($"MIRROR INPUT REJECTED cmd={cmd} reason={reason}");
        return false;
    }

    private static bool PrefixOnRestOrWaitButton()
    {
        if (!MirrorActive) return true;
        if (!turnUnlocked)
        {
            log?.LogWarning("MIRROR INPUT REJECTED cmd=wait reason=turn-locked");
            return false;
        }
        if (MirrorInputMapper.ResolveRest(unlockedOptions, out var cmd, out var reason))
            SubmitMirrorCommand(LiveManager(), cmd);
        else
            log?.LogWarning($"MIRROR INPUT REJECTED cmd={cmd} reason={reason}");
        return false;
    }

    private static bool PrefixFreezeAILogic(ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (!MirrorActive) return true;
        __result = null;
        return false;
    }

    private static bool PrefixGuardSideEffect() => !Guarded;

    private static void PrefixResetOnSaveLoad()
    {
        try
        {
            RestoreTimeScale();
            ResetMirrorCameraAndScreen();
            ResetNativeBattleResultState();
            ClearBattleUiBanners();
            delayedExit.Reset();
            presentation.Reset();
            optimisticMove.Reset();
            tracker.Reset();
            mirrorActors.Clear();
            dyingActorLookup.Clear();
            dyingActors.Clear();
            turnUnlocked = false;
            pendingLock = false;
            exiting = false;
            exitingEncounter = Guid.Empty;
            failedEncounter = Guid.Empty;
            pendingWinEncounter = Guid.Empty;
            pendingWinSnapshot = null;
            pendingWinReason = null;
            lastTerminalSnapshotJson = null;
            replayingFx = false;
            knockoutShown = false;
            bannerShown = false;
            replayedLiveSkillExpLog = false;
            fxReplayedCount = 0;
            lastReplayedSfxClip = null;
            lastReplayedSfxTick = 0;
            SetProbeSuppressed(false);
            MirrorRewardSync.ResetOnSaveLoad();
            log?.LogInfo("MIRROR RESET reason=save-load");
        }
        catch { }
    }

    private static void TryPatchAllPrefixes(Type type, string method, string callback)
    {
        try
        {
            var patch = new HarmonyMethod(typeof(MirrorBattleController), callback);
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (m.Name != method) continue;
                hooks.Patch(m, prefix: patch);
            }
        }
        catch { }
    }

    // ---- Helpers ----

    private static BattleManager LiveManager()
    {
        var current = BattleManager.instance;
        return current || !BattleManager.HasInstance ? current : BattleManager.Instance;
    }

    private static void SetProbeSuppressed(bool value)
    {
        try { probeSuppressedProp?.SetValue(null, value); } catch { }
    }

    private static void PatchPrefix(Type type, string method, Type[] parameterTypes, string callback)
    {
        var target = parameterTypes == null
            ? AccessTools.DeclaredMethod(type, method)
            : AccessTools.DeclaredMethod(type, method, parameterTypes);
        if (target == null) throw new MissingMethodException(type.FullName, method);
        hooks.Patch(target, prefix: new HarmonyMethod(typeof(MirrorBattleController), callback));
    }

    private static void PatchPostfix(Type type, string method, Type[] parameterTypes, string callback)
    {
        var target = parameterTypes == null
            ? AccessTools.DeclaredMethod(type, method)
            : AccessTools.DeclaredMethod(type, method, parameterTypes);
        if (target == null) throw new MissingMethodException(type.FullName, method);
        hooks.Patch(target, postfix: new HarmonyMethod(typeof(MirrorBattleController), callback));
    }
}
