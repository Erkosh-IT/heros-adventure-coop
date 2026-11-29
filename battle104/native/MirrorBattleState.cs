using System;
using System.Collections.Generic;
using System.Text.Json;

namespace HerosAdventureCoop.Battle;

internal readonly record struct MirrorActorState(
    int InstanceId,
    int TemplateId,
    int Team,
    bool IsAi,
    int X,
    int Y,
    int Hp,
    int HpMax,
    int Ep,
    int EpMax,
    bool Alive);

internal readonly record struct MirrorCastEvent(
    int Seq,
    int AttackerId,
    int SkillId,
    int TargetX,
    int TargetY);

internal static class MirrorHitFlags
{
    internal const int Crit = 1;
    internal const int Back = 2;
    internal const int Side = 4;
    internal const int Dodge = 8;
    internal const int Block = 16;
    internal const int Lethal = 32;
}

internal readonly record struct MirrorHitEvent(
    int TargetId,
    int Damage,
    int Flags)
{
    internal bool IsCrit => (Flags & MirrorHitFlags.Crit) != 0;
    internal bool IsBack => (Flags & MirrorHitFlags.Back) != 0;
    internal bool IsSide => (Flags & MirrorHitFlags.Side) != 0;
    internal bool IsDodge => (Flags & MirrorHitFlags.Dodge) != 0;
    internal bool IsBlock => (Flags & MirrorHitFlags.Block) != 0;
    internal bool IsLethal => (Flags & MirrorHitFlags.Lethal) != 0;
}

internal enum MirrorFxKind
{
    Text = 1,
    KungfuBanner = 2,
    Vfx = 3,
    Anim = 4,
    HitFlash = 5,
    Dodge = 6,
    Knockout = 7,
    CameraShake = 8,
    CameraFocus = 9,
    ScreenDarker = 10,
    Sfx = 11,
    SpecialVfx = 12,
    SimpleAnim = 13,
    Log = 14
}

internal readonly record struct MirrorFxEvent(
    int Seq,
    MirrorFxKind Kind,
    int ActorId,
    string Text,
    int ColorRgba,
    int Param1,
    int Param2,
    string SubText)
{
    internal bool ShowMegaBlow => Kind == MirrorFxKind.Text && (Param2 & 1) != 0;
    internal bool IsInstantKill => Kind == MirrorFxKind.Text && (Param2 & 2) != 0;
    internal float PosOffset => Kind == MirrorFxKind.Text ? ((Param2 >> 2) & 0x3F) / 20f : 0f;
    internal float SizeRate => Kind == MirrorFxKind.Text ? Math.Clamp(Param1, 50, 250) / 100f : 1f;
    internal bool IsSpBanner => Kind == MirrorFxKind.KungfuBanner && Param1 != 0;
    internal int X => Kind is MirrorFxKind.Vfx or MirrorFxKind.SpecialVfx ? ActorId : 0;
    internal int Y => Kind is MirrorFxKind.Vfx or MirrorFxKind.SpecialVfx ? ColorRgba : 0;
    internal int Dir => Kind switch
    {
        MirrorFxKind.Vfx => Param1,
        MirrorFxKind.Anim => Param1,
        MirrorFxKind.Dodge => Param1,
        _ => 0
    };
    internal bool HasHit => Kind == MirrorFxKind.Vfx && Param2 != 0;
    internal float ShakeDuration => Kind == MirrorFxKind.CameraShake ? Math.Clamp(Param1, 20, 3000) / 1000f : 0f;
    internal float ShakeStrength => Kind == MirrorFxKind.CameraShake ? Math.Clamp(Param2, 1, 5000) / 100f : 0f;
    internal bool IsCameraFocus => Kind == MirrorFxKind.CameraFocus && ActorId != 0;
    internal float FocusSize => Kind == MirrorFxKind.CameraFocus ? Math.Clamp(Param1, 0, 5000) / 100f : 0f;
    internal float FocusSpeed => Kind == MirrorFxKind.CameraFocus ? Math.Clamp(Param2, 0, 5000) / 100f : 0f;
    internal bool ShowScreenDarker => Kind == MirrorFxKind.ScreenDarker && ActorId != 0;
    internal float ScreenDarkerTime => Kind == MirrorFxKind.ScreenDarker ? Math.Clamp(Param1, 0, 3000) / 1000f : 0f;
    internal float SfxVolume => Kind == MirrorFxKind.Sfx ? Math.Clamp(Param1, 1, 200) / 100f : 1f;
    internal bool SfxOneShot => Kind == MirrorFxKind.Sfx && (Param2 & 1) != 0;
    internal bool SfxStopAll => Kind == MirrorFxKind.Sfx && (Param2 & 2) != 0;
    internal int SimpleAnimType => Kind == MirrorFxKind.SimpleAnim ? Param1 : 0;
    internal float SimpleAnimDuration => Kind == MirrorFxKind.SimpleAnim ? Math.Clamp(Param2, 20, 2000) / 1000f : 0.2f;

    internal static bool IsSuppressedSfxClip(string clip)
    {
        if (string.IsNullOrEmpty(clip)) return true;
        return clip.StartsWith("UI_", StringComparison.OrdinalIgnoreCase) ||
               clip.StartsWith("Button", StringComparison.OrdinalIgnoreCase) ||
               clip.StartsWith("Click", StringComparison.OrdinalIgnoreCase) ||
               clip.StartsWith("Effect/skill", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsPrivateHostRewardLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        bool hasGained = line.IndexOf("gained ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf("获得", StringComparison.Ordinal) >= 0;
        if (!hasGained) return false;
        bool isSkillExp = (line.IndexOf("'s ", StringComparison.Ordinal) >= 0 || line.IndexOf("的", StringComparison.Ordinal) >= 0) &&
                          (line.IndexOf("EXP", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("经验", StringComparison.Ordinal) >= 0);
        if (isSkillExp) return false;
        if (line.IndexOf("Courage", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("Spirit", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("Morale", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("Rage", StringComparison.OrdinalIgnoreCase) >= 0 ||
            line.IndexOf("勇气", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("战意", StringComparison.Ordinal) >= 0 ||
            line.IndexOf("士气", StringComparison.Ordinal) >= 0)
            return false;
        return true;
    }

    internal static bool IsToastNotificationLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        if (IsPrivateHostRewardLog(line)) return false;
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
}

internal static class MirrorVisualMaskPolicy
{
    // Authority-side visual masking (hiding remote Guest -1 range tiles & action bar on Host)
    // must NEVER run on a Mirror Battle client (when MirrorBattleController.Guarded == true).
    internal static bool ShouldMaskAuthorityMoveMarks(bool mirrorGuarded, bool isOwnedRemoteTurn) =>
        !mirrorGuarded && isOwnedRemoteTurn;
}

internal sealed class MirrorOptimisticMove
{
    internal const long DefaultTtlMs = 1500;
    internal bool Active { get; private set; }
    internal int TargetX { get; private set; }
    internal int TargetY { get; private set; }
    internal long ExpiresAtTick { get; private set; }

    internal void Begin(int x, int y, long nowTick, long ttlMs = DefaultTtlMs)
    {
        Active = true;
        TargetX = x;
        TargetY = y;
        ExpiresAtTick = nowTick + Math.Max(100, ttlMs);
    }

    internal bool IsExpired(long nowTick) => Active && nowTick > ExpiresAtTick;

    internal bool ShouldSkipConfirmMove(int actorId, int x, int y, long nowTick)
    {
        if (!Active || actorId != -1) return false;
        if (nowTick > ExpiresAtTick)
        {
            Reset();
            return false;
        }
        bool matched = x == TargetX && y == TargetY;
        Reset();
        return matched;
    }

    internal void Reset()
    {
        Active = false;
        TargetX = 0;
        TargetY = 0;
        ExpiresAtTick = 0;
    }
}

internal sealed class MirrorSnapshot
{
    internal int Map { get; init; }
    internal int RoamingMap { get; init; }
    internal int Mode { get; init; }
    internal bool Story { get; init; }
    internal int? Turn { get; init; }
    internal string Outcome { get; init; }
    internal int CenterX { get; init; }
    internal int CenterY { get; init; }
    internal MirrorCastEvent? LastCast { get; init; }
    internal IReadOnlyList<MirrorHitEvent> LastHits { get; init; } = Array.Empty<MirrorHitEvent>();
    internal IReadOnlyList<MirrorFxEvent> FxEvents { get; init; } = Array.Empty<MirrorFxEvent>();
    internal IReadOnlyList<MirrorActorState> Actors { get; init; } = Array.Empty<MirrorActorState>();

    internal bool HasTerminalOutcome => !string.IsNullOrEmpty(Outcome);

    internal static bool TryParse(string json, out MirrorSnapshot snapshot, out string reason)
    {
        snapshot = null;
        reason = "invalid-snapshot";
        if (string.IsNullOrEmpty(json) || json.Length > 2048) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("v", out var version) || version.GetInt32() != 1 ||
                !root.TryGetProperty("actors", out var actorsEl) || actorsEl.ValueKind != JsonValueKind.Array)
                return false;

            int map = root.TryGetProperty("map", out var mapEl) && mapEl.ValueKind == JsonValueKind.Number ? mapEl.GetInt32() : 0;
            int rmap = root.TryGetProperty("rmap", out var rmapEl) && rmapEl.ValueKind == JsonValueKind.Number ? rmapEl.GetInt32() : 0;
            int mode = root.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind == JsonValueKind.Number ? modeEl.GetInt32() : 0;
            bool story = root.TryGetProperty("story", out var storyEl) && storyEl.ValueKind == JsonValueKind.True;
            int? turn = root.TryGetProperty("turn", out var turnEl) && turnEl.ValueKind == JsonValueKind.Number ? turnEl.GetInt32() : (int?)null;
            string outcome = null;
            if (root.TryGetProperty("outcome", out var outcomeEl) && outcomeEl.ValueKind == JsonValueKind.String)
                outcome = outcomeEl.GetString();
            MirrorCastEvent? lastCast = null;
            if (root.TryGetProperty("cast", out var castEl) && castEl.ValueKind == JsonValueKind.Array && castEl.GetArrayLength() == 5)
            {
                int cSeq = castEl[0].GetInt32();
                int cAttacker = castEl[1].GetInt32();
                int cSkill = castEl[2].GetInt32();
                int cTx = castEl[3].GetInt32();
                int cTy = castEl[4].GetInt32();
                if (cSeq > 0 && cSkill > 0)
                    lastCast = new MirrorCastEvent(cSeq, cAttacker, cSkill, cTx, cTy);
            }
            var lastHits = new List<MirrorHitEvent>();
            if (root.TryGetProperty("hits", out var hitsEl) && hitsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var hRow in hitsEl.EnumerateArray())
                {
                    if (hRow.ValueKind != JsonValueKind.Array || hRow.GetArrayLength() != 3) continue;
                    int hTarget = hRow[0].GetInt32();
                    int hDmg = Math.Max(0, hRow[1].GetInt32());
                    int hFlags = hRow[2].GetInt32() & 0x3F;
                    lastHits.Add(new MirrorHitEvent(hTarget, hDmg, hFlags));
                    if (lastHits.Count >= 8) break;
                }
            }

            var fxEvents = new List<MirrorFxEvent>();
            if (root.TryGetProperty("fx", out var fxEl) && fxEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var fRow in fxEl.EnumerateArray())
                {
                    if (fRow.ValueKind != JsonValueKind.Array || fRow.GetArrayLength() < 2) continue;
                    int seq = fRow[0].GetInt32();
                    int kindInt = fRow[1].GetInt32();
                    if (seq <= 0 || kindInt < 1 || kindInt > 14) continue;
                    var kind = (MirrorFxKind)kindInt;
                    int len = fRow.GetArrayLength();
                    if (kind == MirrorFxKind.Text && len >= 7)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), fRow[3].GetString() ?? "", fRow[4].GetInt32(), fRow[5].GetInt32(), fRow[6].GetInt32(), null));
                    else if (kind == MirrorFxKind.KungfuBanner && len >= 7)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), fRow[3].GetString() ?? "", fRow[4].GetInt32(), fRow[6].GetInt32(), 0, fRow[5].GetString() ?? ""));
                    else if (kind == MirrorFxKind.Vfx && len >= 7)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[3].GetInt32(), fRow[2].GetString() ?? "", fRow[4].GetInt32(), fRow[5].GetInt32(), fRow[6].GetInt32(), null));
                    else if (kind == MirrorFxKind.Anim && len >= 5)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), fRow[3].GetString() ?? "", 0, fRow[4].GetInt32(), 0, null));
                    else if (kind == MirrorFxKind.HitFlash && len >= 3)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), null, 0, 0, 0, null));
                    else if (kind == MirrorFxKind.Dodge && len >= 4)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), null, 0, fRow[3].GetInt32(), 0, null));
                    else if (kind == MirrorFxKind.Knockout)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, 0, null, 0, 0, 0, null));
                    else if (kind == MirrorFxKind.CameraShake && len >= 4)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, 0, null, 0, fRow[2].GetInt32(), fRow[3].GetInt32(), null));
                    else if (kind == MirrorFxKind.CameraFocus && len >= 5)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), null, 0, fRow[3].GetInt32(), fRow[4].GetInt32(), null));
                    else if (kind == MirrorFxKind.ScreenDarker && len >= 4)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), null, 0, fRow[3].GetInt32(), 0, null));
                    else if (kind == MirrorFxKind.Sfx && len >= 5)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, 0, fRow[2].GetString() ?? "", 0, fRow[3].GetInt32(), fRow[4].GetInt32(), null));
                    else if (kind == MirrorFxKind.SpecialVfx && len >= 4)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), null, fRow[3].GetInt32(), 0, 0, null));
                    else if (kind == MirrorFxKind.SimpleAnim && len >= 5)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, fRow[2].GetInt32(), null, 0, fRow[3].GetInt32(), fRow[4].GetInt32(), null));
                    else if (kind == MirrorFxKind.Log && len >= 3)
                        fxEvents.Add(new MirrorFxEvent(seq, kind, 0, fRow[2].GetString() ?? "", 0, 0, 0, null));
                    if (fxEvents.Count >= 24) break;
                }
            }

            var list = new List<MirrorActorState>(actorsEl.GetArrayLength());
            int sumX = 0, sumY = 0, aliveCount = 0;
            int? hostX = null, hostY = null;
            foreach (var row in actorsEl.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 16) return false;
                var actor = new MirrorActorState(
                    InstanceId: row[0].GetInt32(),
                    TemplateId: row[1].GetInt32(),
                    Team: row[2].GetInt32(),
                    IsAi: row[3].GetInt32() != 0,
                    X: row[4].GetInt32(),
                    Y: row[5].GetInt32(),
                    Hp: row[6].GetInt32(),
                    HpMax: row[7].GetInt32(),
                    Ep: row[8].GetInt32(),
                    EpMax: row[9].GetInt32(),
                    Alive: row[15].GetInt32() != 0);
                list.Add(actor);
                if (actor.Alive)
                {
                    sumX += actor.X;
                    sumY += actor.Y;
                    aliveCount++;
                    if (actor.Team == 0 && actor.InstanceId > 0 && hostX == null)
                    {
                        hostX = actor.X;
                        hostY = actor.Y;
                    }
                }
            }

            if (list.Count == 0 || list.Count > 12)
            {
                reason = "unsupported-actor-count-" + list.Count;
                return false;
            }

            int centerX = hostX ?? (aliveCount > 0 ? sumX / aliveCount : list[0].X);
            int centerY = hostY ?? (aliveCount > 0 ? sumY / aliveCount : list[0].Y);
            snapshot = new MirrorSnapshot
            {
                Map = map,
                RoamingMap = rmap,
                Mode = mode,
                Story = story,
                Turn = turn,
                Outcome = outcome,
                CenterX = centerX,
                CenterY = centerY,
                LastCast = lastCast,
                LastHits = lastHits,
                FxEvents = fxEvents,
                Actors = list
            };
            reason = null;
            return true;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is FormatException)
        {
            reason = "invalid-snapshot:" + e.GetType().Name;
            return false;
        }
    }
}

internal sealed class MirrorDiff
{
    internal List<MirrorActorState> Added { get; } = new();
    internal List<MirrorActorState> Moved { get; } = new();
    internal List<MirrorActorState> StatsChanged { get; } = new();
    internal List<(int InstanceId, int Damage)> Damaged { get; } = new();
    internal List<MirrorHitEvent> Hits { get; } = new();
    internal List<MirrorFxEvent> FxEvents { get; } = new();
    internal List<MirrorActorState> Died { get; } = new();
    internal List<int> Removed { get; } = new();
    internal MirrorCastEvent? Cast { get; set; }
    internal bool TurnChanged { get; set; }
    internal int? NewTurn { get; set; }
    internal int AliveCount { get; set; }
    internal bool ShouldLogSync => Added.Count > 0 || Died.Count > 0 || Removed.Count > 0 || TurnChanged;
}

internal sealed class MirrorStateTracker
{
    private readonly Dictionary<int, MirrorActorState> known = new();
    private string lastRaw;
    private int lastCastSeq;
    private int lastHitsCastSeq;
    private int lastFxSeq;
    internal bool HasNativeFx { get; private set; }
    internal Guid Encounter { get; private set; }
    internal bool Active { get; private set; }
    internal int Revision { get; private set; }
    internal int? CurrentTurn { get; private set; }
    internal MirrorSnapshot LatestSnapshot { get; private set; }
    internal IReadOnlyDictionary<int, MirrorActorState> KnownActors => known;

    internal static bool ShouldEnter(
        Guid encounter,
        bool mirrorEnabled,
        bool isRoaming,
        int currentRoamingMap,
        bool inNativeBattle,
        bool inDialog,
        string remoteState,
        out MirrorSnapshot snapshot,
        out string reason)
    {
        snapshot = null;
        if (!mirrorEnabled) { reason = "mirror-disabled"; return false; }
        if (encounter == Guid.Empty) { reason = "no-encounter"; return false; }
        if (!isRoaming) { reason = "not-roaming"; return false; }
        if (inNativeBattle) { reason = "in-native-battle"; return false; }
        if (inDialog) { reason = "in-dialog"; return false; }
        if (!CoopMapPolicy.IsStandardRoamingMap(currentRoamingMap, false)) { reason = "wrong-roaming-map-" + currentRoamingMap; return false; }
        if (string.IsNullOrEmpty(remoteState)) { reason = "no-remote-state"; return false; }
        if (!NormalEncounterBridge.TryRead(remoteState, out var normal, out reason)) return false;
        if (!CoopMapPolicy.IsSameRoamingMap(currentRoamingMap, false, normal.Map)) { reason = "snapshot-rmap-" + normal.Map + "-ne-" + currentRoamingMap; return false; }
        if (!MirrorSnapshot.TryParse(remoteState, out snapshot, out reason)) return false;
        if (snapshot.Mode != 1) { reason = "mode-" + snapshot.Mode + "-not-instant"; return false; }
        if (snapshot.HasTerminalOutcome) { reason = "already-terminal"; return false; }
        reason = null;
        return true;
    }

    internal MirrorDiff Begin(Guid encounter, MirrorSnapshot initial, string rawJson = null)
    {
        Reset();
        Encounter = encounter;
        Active = true;
        Revision = 1;
        CurrentTurn = initial.Turn;
        LatestSnapshot = initial;
        lastRaw = rawJson;
        lastCastSeq = initial.LastCast?.Seq ?? 0;
        lastHitsCastSeq = (initial.LastCast.HasValue && initial.LastHits != null && initial.LastHits.Count > 0) ? initial.LastCast.Value.Seq : 0;
        lastFxSeq = 0;
        HasNativeFx = false;
        if (initial.FxEvents != null)
        {
            for (int i = 0; i < initial.FxEvents.Count; i++)
                if (initial.FxEvents[i].Seq > lastFxSeq) lastFxSeq = initial.FxEvents[i].Seq;
            if (lastFxSeq > 0) HasNativeFx = true;
        }
        var diff = new MirrorDiff { TurnChanged = true, NewTurn = initial.Turn };
        int alive = 0;
        for (int i = 0; i < initial.Actors.Count; i++)
        {
            var a = initial.Actors[i];
            known[a.InstanceId] = a;
            if (a.Alive)
            {
                diff.Added.Add(a);
                alive++;
            }
        }
        diff.AliveCount = alive;
        return diff;
    }

    internal MirrorDiff Apply(MirrorSnapshot next, string rawJson = null)
    {
        if (!Active || next == null) return null;
        if (rawJson != null && rawJson == lastRaw) return null;
        lastRaw = rawJson;
        Revision++;
        LatestSnapshot = next;

        var diff = new MirrorDiff { NewTurn = next.Turn };
        if (next.LastCast is { } castEv)
        {
            if (castEv.Seq > lastCastSeq)
            {
                lastCastSeq = castEv.Seq;
                diff.Cast = castEv;
            }
            if (next.LastHits != null && next.LastHits.Count > 0 && castEv.Seq > lastHitsCastSeq)
            {
                lastHitsCastSeq = castEv.Seq;
                diff.Hits.AddRange(next.LastHits);
            }
        }
        if (next.FxEvents != null && next.FxEvents.Count > 0)
        {
            for (int i = 0; i < next.FxEvents.Count; i++)
            {
                var ev = next.FxEvents[i];
                if (ev.Seq > lastFxSeq)
                {
                    lastFxSeq = ev.Seq;
                    HasNativeFx = true;
                    diff.FxEvents.Add(ev);
                }
            }
        }
        if (next.Turn != CurrentTurn)
        {
            diff.TurnChanged = true;
            CurrentTurn = next.Turn;
        }

        var seen = new HashSet<int>();
        int alive = 0;
        for (int i = 0; i < next.Actors.Count; i++)
        {
            var a = next.Actors[i];
            seen.Add(a.InstanceId);
            if (a.Alive) alive++;

            if (!known.TryGetValue(a.InstanceId, out var prev))
            {
                known[a.InstanceId] = a;
                if (a.Alive) diff.Added.Add(a);
                continue;
            }

            known[a.InstanceId] = a;
            if (prev.Hp > a.Hp)
                diff.Damaged.Add((a.InstanceId, prev.Hp - a.Hp));
            if (prev.Alive && !a.Alive)
            {
                diff.Died.Add(a);
                continue;
            }
            if (!prev.Alive && a.Alive)
            {
                diff.Added.Add(a);
                continue;
            }
            if (!a.Alive) continue;

            if (prev.X != a.X || prev.Y != a.Y)
                diff.Moved.Add(a);
            if (prev.Hp != a.Hp || prev.HpMax != a.HpMax || prev.Ep != a.Ep || prev.EpMax != a.EpMax)
                diff.StatsChanged.Add(a);
        }

        var toRemove = new List<int>();
        foreach (var id in known.Keys)
            if (!seen.Contains(id)) toRemove.Add(id);
        for (int i = 0; i < toRemove.Count; i++)
        {
            known.Remove(toRemove[i]);
            diff.Removed.Add(toRemove[i]);
        }

        diff.AliveCount = alive;
        return diff;
    }

    internal bool ShouldExit(Guid currentInvitation, bool linkReady, string remoteState, string completedState, out string reason)
    {
        reason = null;
        if (!Active) return false;
        if (!linkReady) { reason = "link-drop"; return true; }
        if (currentInvitation != Guid.Empty && currentInvitation != Encounter) { reason = "encounter-changed"; return true; }
        if (!string.IsNullOrEmpty(completedState) &&
            MirrorSnapshot.TryParse(completedState, out var completedSnap, out _) &&
            completedSnap.HasTerminalOutcome)
        {
            reason = "outcome:" + completedSnap.Outcome;
            return true;
        }
        if (currentInvitation == Guid.Empty) { reason = "closed"; return true; }
        if (!string.IsNullOrEmpty(remoteState) &&
            MirrorSnapshot.TryParse(remoteState, out var liveSnap, out _) &&
            liveSnap.HasTerminalOutcome)
        {
            reason = "outcome:" + liveSnap.Outcome;
            return true;
        }
        return false;
    }

    internal void Reset()
    {
        known.Clear();
        lastRaw = null;
        lastCastSeq = 0;
        lastHitsCastSeq = 0;
        lastFxSeq = 0;
        HasNativeFx = false;
        Encounter = Guid.Empty;
        Active = false;
        Revision = 0;
        CurrentTurn = null;
        LatestSnapshot = null;
    }
}

internal readonly record struct MirrorGateOffer(Guid Encounter, string Ticket, string[] Options);

internal static class MirrorInputMapper
{
    internal static bool TryParseGateOffer(string evidenceJson, out MirrorGateOffer offer)
    {
        offer = default;
        if (string.IsNullOrEmpty(evidenceJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(evidenceJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("State", out var stateEl) || stateEl.GetString() != "Offered") return false;
            if (!root.TryGetProperty("Encounter", out var encEl) || encEl.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(encEl.GetString(), out var enc) || enc == Guid.Empty) return false;
            if (!root.TryGetProperty("Ticket", out var ticketEl) || ticketEl.ValueKind != JsonValueKind.String) return false;
            string ticket = ticketEl.GetString();
            if (string.IsNullOrEmpty(ticket)) return false;
            if (!root.TryGetProperty("Options", out var optsEl) || optsEl.ValueKind != JsonValueKind.Array) return false;
            var list = new List<string>(optsEl.GetArrayLength());
            foreach (var item in optsEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString();
                    if (!string.IsNullOrEmpty(s)) list.Add(s);
                }
            }
            if (list.Count == 0) return false;
            offer = new MirrorGateOffer(enc, ticket, list.ToArray());
            return true;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is FormatException)
        {
            return false;
        }
    }

    internal static bool TryParseMove(string option, out int x, out int y)
    {
        x = y = 0;
        if (string.IsNullOrEmpty(option) || !option.StartsWith("move:", StringComparison.Ordinal)) return false;
        var parts = option.Split(':');
        return parts.Length == 3 &&
            int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out x) &&
            int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out y);
    }

    internal static bool ResolveMove(int x, int y, IReadOnlyCollection<string> offered, out string command, out string reason)
    {
        command = FormattableString.Invariant($"move:{x}:{y}");
        if (offered == null || offered.Count == 0) { reason = "no-active-offer"; return false; }
        foreach (var opt in offered)
            if (string.Equals(opt, command, StringComparison.Ordinal)) { reason = null; return true; }
        reason = "tile-not-offered";
        return false;
    }

    internal static bool ResolveAttack(int hostEnemyId, int skillId, IReadOnlyCollection<string> offered, out string command, out string reason)
    {
        command = skillId > 0
            ? FormattableString.Invariant($"attack:{hostEnemyId}:{skillId}")
            : FormattableString.Invariant($"attack:{hostEnemyId}");
        if (hostEnemyId <= 0) { reason = "invalid-enemy-id"; return false; }
        if (offered == null || offered.Count == 0) { reason = "no-active-offer"; return false; }
        if (skillId > 0)
        {
            string withSkill = FormattableString.Invariant($"attack:{hostEnemyId}:{skillId}");
            foreach (var opt in offered)
                if (string.Equals(opt, withSkill, StringComparison.Ordinal)) { command = withSkill; reason = null; return true; }
        }
        // Fallback to starter shorthand "attack:<enemyId>" only when explicitly offered (e.g. starter skill 40201)
        if (skillId <= 0 || skillId == 40201)
        {
            string shorthand = FormattableString.Invariant($"attack:{hostEnemyId}");
            foreach (var opt in offered)
                if (string.Equals(opt, shorthand, StringComparison.Ordinal)) { command = shorthand; reason = null; return true; }
        }
        reason = "attack-not-offered";
        return false;
    }

    // v41: Native direct-click Normal Attack resolution when no skill is selected (Moving state).
    // Prefers Basic Attack 40000, then any explicitly provided basicSkillId, then 40000..40099 range.
    internal static bool ResolveDirectBasicAttack(
        int hostEnemyId,
        IReadOnlyCollection<string> offered,
        IReadOnlyCollection<int> basicSkillIds,
        out string command,
        out string reason)
    {
        command = null;
        if (hostEnemyId <= 0) { reason = "invalid-enemy-id"; return false; }
        if (offered == null || offered.Count == 0) { reason = "no-active-offer"; return false; }

        string prefix = FormattableString.Invariant($"attack:{hostEnemyId}:");
        string preferred = prefix + "40000";
        foreach (var opt in offered)
        {
            if (string.Equals(opt, preferred, StringComparison.Ordinal))
            {
                command = preferred;
                reason = null;
                return true;
            }
        }

        if (basicSkillIds != null && basicSkillIds.Count > 0)
        {
            foreach (int bid in basicSkillIds)
            {
                if (bid <= 0) continue;
                string candidate = prefix + bid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                foreach (var opt in offered)
                {
                    if (string.Equals(opt, candidate, StringComparison.Ordinal))
                    {
                        command = candidate;
                        reason = null;
                        return true;
                    }
                }
            }
        }

        foreach (var opt in offered)
        {
            if (opt != null && opt.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(opt.Substring(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int sid) &&
                sid >= 40000 && sid <= 40099)
            {
                command = opt;
                reason = null;
                return true;
            }
        }

        reason = "basic-attack-not-offered";
        return false;
    }

    internal static bool ResolveRest(IReadOnlyCollection<string> offered, out string command, out string reason)
    {
        command = "wait";
        if (offered == null || offered.Count == 0) { reason = "no-active-offer"; return false; }
        foreach (var opt in offered)
            if (string.Equals(opt, "wait", StringComparison.Ordinal)) { reason = null; return true; }
        reason = "wait-not-offered";
        return false;
    }
}

// Stage 4: compact r4 reward & Class A mob despawn payload, parser, ledger, and fail-closed filter.
internal readonly record struct RewardItemEntry(int ItemId, int Count);
internal readonly record struct RewardCurrencyEntry(int CurrencyType, long Amount);
internal readonly record struct RewardKillEntry(int TemplateUid, int X, int Y);
internal readonly record struct RewardKungfuExpEntry(int KungfuId, int Exp);

internal sealed class MirrorDelayedExit
{
    internal const long ResultFallbackTimeoutMs = 12000;
    internal const long DismissInputGraceMs = 500;
    internal const long ClosedMinDisplayMs = 1800;

    internal bool Active { get; private set; }
    internal string Reason { get; private set; }
    internal long StartedAtTick { get; private set; }
    internal long ExitAtTick { get; private set; }

    internal static bool IsDelayableOutcome(string reason) =>
        string.Equals(reason, "outcome:Win", StringComparison.Ordinal) ||
        string.Equals(reason, "outcome:Lose", StringComparison.Ordinal);

    internal bool Begin(string reason, long nowTick, long fallbackMs = ResultFallbackTimeoutMs)
    {
        if (Active || !IsDelayableOutcome(reason)) return false;
        Active = true;
        Reason = reason;
        StartedAtTick = nowTick;
        ExitAtTick = nowTick + Math.Max(0, fallbackMs);
        return true;
    }

    internal bool ShouldExitNow(
        bool linkReady,
        Guid currentInvitation,
        Guid trackerEncounter,
        long nowTick,
        bool userDismissed,
        bool bannerFinished,
        out string reason)
    {
        reason = null;
        if (!Active) return false;
        if (!linkReady)
        {
            reason = "link-drop";
            Reset();
            return true;
        }
        if (currentInvitation != Guid.Empty && currentInvitation != trackerEncounter)
        {
            reason = "encounter-changed";
            Reset();
            return true;
        }
        long elapsed = nowTick - StartedAtTick;
        if (userDismissed && elapsed >= DismissInputGraceMs)
        {
            reason = Reason;
            Reset();
            return true;
        }
        if (currentInvitation == Guid.Empty && (bannerFinished || elapsed >= ClosedMinDisplayMs))
        {
            reason = Reason;
            Reset();
            return true;
        }
        if (nowTick >= ExitAtTick)
        {
            reason = Reason;
            Reset();
            return true;
        }
        return false;
    }

    internal void Reset()
    {
        Active = false;
        Reason = null;
        StartedAtTick = 0;
        ExitAtTick = 0;
    }
}

internal sealed class MirrorRewardPayload
{
    internal const int MaxWireLength = 1900;
    internal const string WireMarker = "|r4|";

    internal Guid Encounter { get; init; }
    internal int RoamingMap { get; init; }
    internal int BattleExp { get; init; }
    internal int LivingExp { get; init; }
    internal IReadOnlyList<RewardItemEntry> Items { get; init; } = Array.Empty<RewardItemEntry>();
    internal IReadOnlyList<RewardCurrencyEntry> Currencies { get; init; } = Array.Empty<RewardCurrencyEntry>();
    internal IReadOnlyList<RewardKillEntry> Kills { get; init; } = Array.Empty<RewardKillEntry>();
    internal IReadOnlyList<RewardKungfuExpEntry> KungfuExp { get; init; } = Array.Empty<RewardKungfuExpEntry>();
    internal IReadOnlyList<string> Morals { get; init; } = Array.Empty<string>();
    internal int? GuestHp { get; init; }
    internal int? GuestEp { get; init; }

    internal bool HasAnyEffect =>
        BattleExp > 0 || LivingExp > 0 || Items.Count > 0 || Currencies.Count > 0 || Kills.Count > 0 || KungfuExp.Count > 0 ||
        Morals.Count > 0 || (GuestHp.HasValue && GuestEp.HasValue);

    internal string Serialize()
    {
        var itemsArr = new int[Items.Count][];
        for (int i = 0; i < Items.Count; i++)
            itemsArr[i] = new[] { Items[i].ItemId, Items[i].Count };
        var curArr = new long[Currencies.Count][];
        for (int i = 0; i < Currencies.Count; i++)
            curArr[i] = new[] { (long)Currencies[i].CurrencyType, Currencies[i].Amount };
        var killsArr = new int[Kills.Count][];
        for (int i = 0; i < Kills.Count; i++)
            killsArr[i] = new[] { Kills[i].TemplateUid, Kills[i].X, Kills[i].Y };
        var kexpArr = new int[KungfuExp.Count][];
        for (int i = 0; i < KungfuExp.Count; i++)
            kexpArr[i] = new[] { KungfuExp[i].KungfuId, KungfuExp[i].Exp };
        var obj = new Dictionary<string, object>(11)
        {
            ["e"] = Encounter.ToString("N"),
            ["rmap"] = RoamingMap,
            ["bexp"] = BattleExp,
            ["lexp"] = LivingExp,
            ["items"] = itemsArr,
            ["cur"] = curArr,
            ["kills"] = killsArr,
            ["kexp"] = kexpArr
        };
        if (Morals.Count > 0)
            obj["morals"] = Morals;
        if (GuestHp.HasValue && GuestEp.HasValue)
        {
            obj["ghp"] = GuestHp.Value;
            obj["gep"] = GuestEp.Value;
        }
        return JsonSerializer.Serialize(obj);
    }

    internal static bool TrySplitFinalPayload(string finalPayload, out string terminalState, out string rewardJson)
    {
        terminalState = null;
        rewardJson = null;
        if (string.IsNullOrEmpty(finalPayload) || !finalPayload.StartsWith("end|", StringComparison.Ordinal))
            return false;
        int idx = finalPayload.IndexOf(WireMarker, 4, StringComparison.Ordinal);
        if (idx >= 4)
        {
            terminalState = finalPayload.Substring(4, idx - 4);
            rewardJson = finalPayload.Substring(idx + WireMarker.Length);
        }
        else
        {
            terminalState = finalPayload.Substring(4);
        }
        return true;
    }

    internal static bool TryParseFinal(string finalPayload, out string terminalState, out MirrorRewardPayload reward, out string rewardError)
    {
        reward = null;
        rewardError = null;
        if (!TrySplitFinalPayload(finalPayload, out terminalState, out var rewardJson))
            return false;
        if (string.IsNullOrEmpty(rewardJson))
            return true; // Backward-compatible plain "end|<terminal>"
        TryParse(rewardJson, out reward, out rewardError);
        return true;
    }

    internal static bool TryParse(string json, out MirrorRewardPayload payload, out string reason)
    {
        payload = null;
        reason = "invalid-r4";
        if (string.IsNullOrEmpty(json) || json.Length > MaxWireLength) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (!root.TryGetProperty("e", out var eEl) || eEl.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(eEl.GetString(), out var enc) || enc == Guid.Empty)
            {
                reason = "invalid-encounter";
                return false;
            }
            if (!root.TryGetProperty("rmap", out var rmapEl) || rmapEl.ValueKind != JsonValueKind.Number)
            {
                reason = "missing-rmap";
                return false;
            }
            int rmap = rmapEl.GetInt32();
            if (!CoopMapPolicy.IsStandardRoamingMap(rmap, false))
            {
                reason = "unsupported-rmap-" + rmap;
                return false;
            }
            int bexp = root.TryGetProperty("bexp", out var bEl) && bEl.ValueKind == JsonValueKind.Number ? bEl.GetInt32() : 0;
            int lexp = root.TryGetProperty("lexp", out var lEl) && lEl.ValueKind == JsonValueKind.Number ? lEl.GetInt32() : 0;
            if (bexp < 0 || lexp < 0)
            {
                reason = "negative-exp";
                return false;
            }

            var items = new List<RewardItemEntry>();
            if (root.TryGetProperty("items", out var itemsEl))
            {
                if (itemsEl.ValueKind != JsonValueKind.Array || itemsEl.GetArrayLength() > 64)
                {
                    reason = "invalid-items";
                    return false;
                }
                foreach (var row in itemsEl.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2) { reason = "invalid-item-row"; return false; }
                    int id = row[0].GetInt32();
                    int cnt = row[1].GetInt32();
                    if (id <= 0 || cnt <= 0) { reason = "invalid-item-entry"; return false; }
                    items.Add(new RewardItemEntry(id, cnt));
                }
            }

            var curs = new List<RewardCurrencyEntry>();
            if (root.TryGetProperty("cur", out var curEl))
            {
                if (curEl.ValueKind != JsonValueKind.Array || curEl.GetArrayLength() > 16)
                {
                    reason = "invalid-cur";
                    return false;
                }
                foreach (var row in curEl.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2) { reason = "invalid-cur-row"; return false; }
                    int type = row[0].GetInt32();
                    long amt = row[1].GetInt64();
                    if (type < 0 || amt <= 0) { reason = "invalid-cur-entry"; return false; }
                    curs.Add(new RewardCurrencyEntry(type, amt));
                }
            }

            var kills = new List<RewardKillEntry>();
            if (root.TryGetProperty("kills", out var killsEl))
            {
                if (killsEl.ValueKind != JsonValueKind.Array || killsEl.GetArrayLength() > 12)
                {
                    reason = "invalid-kills";
                    return false;
                }
                foreach (var row in killsEl.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3) { reason = "invalid-kill-row"; return false; }
                    kills.Add(new RewardKillEntry(row[0].GetInt32(), row[1].GetInt32(), row[2].GetInt32()));
                }
            }

            var kexp = new List<RewardKungfuExpEntry>();
            if (root.TryGetProperty("kexp", out var kexpEl))
            {
                if (kexpEl.ValueKind != JsonValueKind.Array || kexpEl.GetArrayLength() > 32)
                {
                    reason = "invalid-kexp";
                    return false;
                }
                foreach (var row in kexpEl.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2) { reason = "invalid-kexp-row"; return false; }
                    int kfId = row[0].GetInt32();
                    int exp = row[1].GetInt32();
                    if (kfId <= 0 || exp <= 0) { reason = "invalid-kexp-entry"; return false; }
                    kexp.Add(new RewardKungfuExpEntry(kfId, exp));
                }
            }

            var morals = new List<string>();
            if (root.TryGetProperty("morals", out var moralsEl))
            {
                if (moralsEl.ValueKind != JsonValueKind.Array || moralsEl.GetArrayLength() > 8)
                {
                    reason = "invalid-morals";
                    return false;
                }
                foreach (var item in moralsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) { reason = "invalid-moral-entry"; return false; }
                    string mk = item.GetString();
                    if (string.IsNullOrWhiteSpace(mk) || mk.Length > 48) { reason = "invalid-moral-entry"; return false; }
                    morals.Add(mk);
                }
            }

            int? ghp = null, gep = null;
            if (root.TryGetProperty("ghp", out var ghpEl) && ghpEl.ValueKind != JsonValueKind.Null)
            {
                if (ghpEl.ValueKind != JsonValueKind.Number) { reason = "invalid-ghp"; return false; }
                int v = ghpEl.GetInt32();
                if (v < 0 || v > 999999) { reason = "invalid-ghp"; return false; }
                ghp = v;
            }
            if (root.TryGetProperty("gep", out var gepEl) && gepEl.ValueKind != JsonValueKind.Null)
            {
                if (gepEl.ValueKind != JsonValueKind.Number) { reason = "invalid-gep"; return false; }
                int v = gepEl.GetInt32();
                if (v < 0 || v > 999999) { reason = "invalid-gep"; return false; }
                gep = v;
            }

            payload = new MirrorRewardPayload
            {
                Encounter = enc,
                RoamingMap = rmap,
                BattleExp = bexp,
                LivingExp = lexp,
                Items = items,
                Currencies = curs,
                Kills = kills,
                KungfuExp = kexp,
                Morals = morals,
                GuestHp = ghp,
                GuestEp = gep
            };
            reason = null;
            return true;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is FormatException || e is OverflowException)
        {
            reason = "invalid-r4:" + e.GetType().Name;
            return false;
        }
    }
}

internal sealed class AppliedEncounterLedger
{
    private readonly HashSet<Guid> applied = new();
    private readonly Queue<Guid> order = new();
    private readonly int maxEntries;

    internal AppliedEncounterLedger(int capacity = 256)
    {
        maxEntries = Math.Max(1, capacity);
    }

    internal int Count => applied.Count;
    internal bool Contains(Guid encounter) => encounter != Guid.Empty && applied.Contains(encounter);

    internal bool TryMarkApplied(Guid encounter)
    {
        if (encounter == Guid.Empty) return false;
        if (!applied.Add(encounter)) return false;
        order.Enqueue(encounter);
        while (order.Count > maxEntries && order.Count > 0)
            applied.Remove(order.Dequeue());
        return true;
    }

    internal void Clear()
    {
        applied.Clear();
        order.Clear();
    }
}

internal enum MirrorRewardSyncOutcome
{
    Applied,
    Deferred,
    Skipped
}

internal static class MirrorRewardPolicy
{
    internal const int MaxMobMatchManhattan = 25;

    // Defer when CurMapId == 0 right after leaving mirror battle; only skip on a proven non-matching loaded map.
    internal static MirrorRewardSyncOutcome CheckRoamingMapReady(int curMapId, int expectedRoamingMap)
    {
        if (curMapId <= 0) return MirrorRewardSyncOutcome.Deferred;
        if (!CoopMapPolicy.IsSameRoamingMap(curMapId, false, expectedRoamingMap))
            return MirrorRewardSyncOutcome.Skipped;
        return MirrorRewardSyncOutcome.Applied;
    }

    // Strict fail-closed roaming mob despawn filter (Stage 4 + v37).
    // Returns null ONLY when every native invariant is proven: alive, non-main, matching standard rmap,
    // non-team/pet, non-unique, non-boss, non-story-surviving, auto-respawning, and non-Player/Functional/Company.
    internal static string CheckMobCandidate(
        int templateUid,
        bool isAlive,
        bool isMainCharacter,
        int curMapId,
        int expectedRoamingMap,
        bool isTeamMemberOrPet,
        bool hasTemplate,
        string npcType,
        bool isUnique,
        bool hasBossIndicator,
        bool couldAutoRespawn = true,
        bool surviveInInstantBattle = false)
    {
        if (!isAlive) return "not-alive";
        if (isMainCharacter) return "main-character";
        if (!CoopMapPolicy.IsStandardRoamingMap(expectedRoamingMap, false)) return "unsupported-rmap-" + expectedRoamingMap;
        if (curMapId != expectedRoamingMap) return "wrong-map-" + curMapId;
        if (isTeamMemberOrPet) return "team-or-pet";
        if (!hasTemplate) return "no-template";
        if (!couldAutoRespawn) return "non-respawning-npc";
        if (string.IsNullOrEmpty(npcType)) return "unknown-npc-type";
        if (npcType == "Player" || npcType == "Functional" || npcType == "Company") return "npcType-" + npcType;
        if (isUnique) return "isUnique";
        if (hasBossIndicator) return "hasBossIndicator";
        if (surviveInInstantBattle) return "surviveInInstantBattle";
        return WildEncounter.NativeReason(templateUid, npcType, isUnique, hasBossIndicator, surviveInInstantBattle);
    }
}

internal static class MirrorVitalsPolicy
{
    internal static bool TryResolveGuestVitals(
        MirrorRewardPayload reward,
        MirrorSnapshot terminalSnapshot,
        out int rawHp,
        out int rawEp,
        out string source)
    {
        if (reward?.GuestHp is int rhp && reward.GuestEp is int rep)
        {
            rawHp = Math.Max(0, rhp);
            rawEp = Math.Max(0, rep);
            source = "r4";
            return true;
        }
        if (terminalSnapshot != null)
        {
            for (int i = 0; i < terminalSnapshot.Actors.Count; i++)
            {
                var a = terminalSnapshot.Actors[i];
                if (a.InstanceId == -1)
                {
                    rawHp = Math.Max(0, a.Hp);
                    rawEp = Math.Max(0, a.Ep);
                    source = "snapshot";
                    return true;
                }
            }
        }
        rawHp = 0;
        rawEp = 0;
        source = null;
        return false;
    }

    internal static void ClampVitals(int rawHp, int rawEp, int localMaxHp, int localMaxEp, out int clampedHp, out int clampedEp)
    {
        int safeMaxHp = Math.Max(1, localMaxHp);
        int safeMaxEp = Math.Max(0, localMaxEp);
        clampedHp = Math.Clamp(rawHp, 1, safeMaxHp);
        clampedEp = Math.Clamp(rawEp, 0, safeMaxEp);
    }
}

internal enum MirrorPresentationStepKind
{
    Move,
    Cast,
    Hit,
    TurnFocus,
    Knockout,
    ResultBanner
}

internal sealed class MirrorPresentationStep
{
    internal MirrorPresentationStepKind Kind { get; init; }
    internal long DurationMs { get; init; }
    internal MirrorActorState? MovedActor { get; init; }
    internal MirrorCastEvent? CastEvent { get; init; }
    internal IReadOnlyList<(int InstanceId, int Damage)> Damaged { get; init; } = Array.Empty<(int, int)>();
    internal IReadOnlyList<MirrorHitEvent> Hits { get; init; } = Array.Empty<MirrorHitEvent>();
    internal IReadOnlyList<MirrorActorState> StatsChanged { get; init; } = Array.Empty<MirrorActorState>();
    internal IReadOnlyList<MirrorActorState> Died { get; init; } = Array.Empty<MirrorActorState>();
    internal IReadOnlyList<int> Removed { get; init; } = Array.Empty<int>();
    internal int? NewTurn { get; init; }
    internal string OutcomeReason { get; init; }
}

internal sealed class MirrorPresentationQueue
{
    internal const long CastWindupMs = 220;
    internal const long HitRecoveryMs = 240;
    internal const long DeathRecoveryMs = 480;
    internal const long KnockoutDurationMs = 1350;
    internal const long LethalFxWaitTimeoutMs = 950;
    internal const int MaxQueuedSteps = 48;

    private readonly Queue<MirrorPresentationStep> steps = new();
    private long busyUntilTick;
    private long lethalFxDeadlineTick;

    internal int Count => steps.Count;
    internal bool WaitingLethalFx { get; private set; }
    internal bool KnockoutFxSeen { get; private set; }
    internal bool EndingQueued { get; private set; }
    internal bool EndingPending => WaitingLethalFx || EndingQueued;
    internal string EndingReason { get; private set; }
    internal bool IsBusy(long nowTick) => steps.Count > 0 || WaitingLethalFx || nowTick < busyUntilTick;

    internal void EnqueueDiff(MirrorDiff diff, Func<int, (int X, int Y)?> currentPosLookup = null, bool hasNativeFx = false)
    {
        if (diff == null) return;
        for (int i = 0; i < diff.Moved.Count; i++)
        {
            var a = diff.Moved[i];
            int dist = 1;
            var cur = currentPosLookup?.Invoke(a.InstanceId);
            if (cur.HasValue)
                dist = Math.Max(1, Math.Abs(a.X - cur.Value.X) + Math.Abs(a.Y - cur.Value.Y));
            long dur = hasNativeFx ? 0L : Math.Clamp(dist * 85L, 120L, 380L);
            EnqueueBounded(new MirrorPresentationStep
            {
                Kind = MirrorPresentationStepKind.Move,
                MovedActor = a,
                DurationMs = dur
            });
        }

        if (diff.Cast is { } cast && !hasNativeFx)
        {
            EnqueueBounded(new MirrorPresentationStep
            {
                Kind = MirrorPresentationStepKind.Cast,
                CastEvent = cast,
                DurationMs = CastWindupMs
            });
        }

        if (diff.Cast.HasValue || diff.Hits.Count > 0 || diff.Damaged.Count > 0 || diff.StatsChanged.Count > 0 ||
            diff.Died.Count > 0 || diff.Removed.Count > 0)
        {
            long recovery = hasNativeFx
                ? 0
                : (diff.Died.Count > 0
                    ? DeathRecoveryMs
                    : (diff.Cast.HasValue || diff.Hits.Count > 0 || diff.Damaged.Count > 0 ? HitRecoveryMs : 0));
            EnqueueBounded(new MirrorPresentationStep
            {
                Kind = MirrorPresentationStepKind.Hit,
                Damaged = diff.Damaged.Count > 0 ? diff.Damaged.ToArray() : Array.Empty<(int, int)>(),
                Hits = diff.Hits.Count > 0 ? diff.Hits.ToArray() : Array.Empty<MirrorHitEvent>(),
                StatsChanged = diff.StatsChanged.Count > 0 ? diff.StatsChanged.ToArray() : Array.Empty<MirrorActorState>(),
                Died = diff.Died.Count > 0 ? diff.Died.ToArray() : Array.Empty<MirrorActorState>(),
                Removed = diff.Removed.Count > 0 ? diff.Removed.ToArray() : Array.Empty<int>(),
                DurationMs = recovery
            });
        }

        if (diff.TurnChanged || diff.Added.Count > 0)
        {
            EnqueueBounded(new MirrorPresentationStep
            {
                Kind = MirrorPresentationStepKind.TurnFocus,
                NewTurn = diff.NewTurn,
                DurationMs = 0
            });
        }
    }

    internal bool BeginEnding(string outcomeReason, long nowTick, bool waitForLethalFx)
    {
        if (EndingPending || !MirrorDelayedExit.IsDelayableOutcome(outcomeReason)) return false;
        if (!waitForLethalFx || KnockoutFxSeen)
            return EnqueueEnding(outcomeReason);
        WaitingLethalFx = true;
        EndingReason = outcomeReason;
        lethalFxDeadlineTick = nowTick + LethalFxWaitTimeoutMs;
        return true;
    }

    internal bool NotifyKnockoutFx(long nowTick)
    {
        KnockoutFxSeen = true;
        if (!WaitingLethalFx) return false;
        WaitingLethalFx = false;
        return EnqueueEnding(EndingReason);
    }

    internal bool TickEndingWait(long nowTick)
    {
        if (!WaitingLethalFx || nowTick < lethalFxDeadlineTick) return false;
        WaitingLethalFx = false;
        return EnqueueEnding(EndingReason);
    }

    internal bool EnqueueEnding(string outcomeReason)
    {
        if (EndingQueued || !MirrorDelayedExit.IsDelayableOutcome(outcomeReason)) return false;
        WaitingLethalFx = false;
        EndingQueued = true;
        EndingReason = outcomeReason;
        steps.Enqueue(new MirrorPresentationStep
        {
            Kind = MirrorPresentationStepKind.Knockout,
            OutcomeReason = outcomeReason,
            DurationMs = KnockoutDurationMs
        });
        steps.Enqueue(new MirrorPresentationStep
        {
            Kind = MirrorPresentationStepKind.ResultBanner,
            OutcomeReason = outcomeReason,
            DurationMs = 0
        });
        return true;
    }

    internal bool TryDequeueReady(long nowTick, out MirrorPresentationStep step)
    {
        step = null;
        if (steps.Count == 0 || nowTick < busyUntilTick) return false;
        step = steps.Dequeue();
        busyUntilTick = step.DurationMs > 0 ? nowTick + step.DurationMs : nowTick;
        return true;
    }

    internal void Reset()
    {
        steps.Clear();
        busyUntilTick = 0;
        lethalFxDeadlineTick = 0;
        WaitingLethalFx = false;
        KnockoutFxSeen = false;
        EndingQueued = false;
        EndingReason = null;
    }

    private void EnqueueBounded(MirrorPresentationStep step)
    {
        while (steps.Count >= MaxQueuedSteps)
            steps.Dequeue();
        steps.Enqueue(step);
    }
}
