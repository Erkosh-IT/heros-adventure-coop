using System;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Text.Json;
using BepInEx.Logging;
using HerosAdventureCoop.Net;
using HerosAdventureCoop.Stash;
using UnityEngine;

namespace HerosAdventureCoop;

// A symmetric read-only observation channel between the paired games.
// Either peer can publish its own native encounter over outWire while receiving
// peer invitations over inWire. No packet invokes battle entry, a turn, a reward or a story callback.
internal static class BattleRuntime
{
    private static WithdrawalWire outWire, inWire;
    private static ManualLogSource log;
    private static Guid outChannel, inChannel;
    private static Guid outEncounter, outConsent, outApproved;
    private static Guid inEncounter, inConsent;
    private static long outRevision, inRevision, lastPoll;
    private static string outPrevious;
    private static bool host, outConnected, inConnected, connected;
    internal static bool IsAuthority => outEncounter != Guid.Empty;
    internal static Guid RemoteInvitation => inEncounter;
    internal static Guid Invitation => outEncounter != Guid.Empty ? outEncounter : inEncounter;
    internal static string RemoteState { get; private set; }
    internal static Guid LastCompletedEncounter { get; private set; }
    internal static string LastCompletedState { get; private set; }
    internal static string LastCompletedRewards { get; private set; }
    internal static string VolunteerDescriptor { get; private set; }
    internal static string VolunteerLoadout { get; private set; }
    private static bool volunteerConflict;
    private static string lastUnsupportedReason;
    internal static string ObserveKeyLabel { get; set; } = "configured Observe key";

    internal static void Start(ManualLogSource logger, bool isHost, string address, int port, string token, int reversePort = 0, CoopNetworkSettings net = null)
    {
        log = logger;
        host = isHost;
        int fwdPort = port;
        int revPort = reversePort > 0 ? reversePort : checked(port + 2);
        bool lan = net?.AllowNonLoopback == true;
        string bindIp = lan ? net.BindAddress : null;
        string targetIp = lan ? net.HostAddress : address;
        bool? listenMode = lan ? isHost : null;
        string secret = lan ? net.SharedSecret : null;
        try
        {
            // Domain-separate both pairing keys and channel identifiers from stash traffic and from each other.
            using var mac = new HMACSHA256(Convert.FromHexString(token));
            byte[] fwdKey = mac.ComputeHash(Encoding.ASCII.GetBytes("Hero/battle-observation/0.10.0"));
            byte[] revKey = mac.ComputeHash(Encoding.ASCII.GetBytes("Hero/battle-observation-reverse/0.10.0"));
            try
            {
                var fwdChannel = new Guid(fwdKey.AsSpan(16, 16));
                var revChannel = new Guid(revKey.AsSpan(16, 16));
                string fwdToken = Convert.ToHexString(fwdKey.AsSpan(0, 16));
                string revToken = Convert.ToHexString(revKey.AsSpan(0, 16));
                if (host)
                {
                    outChannel = fwdChannel;
                    inChannel = revChannel;
                    outWire = new WithdrawalWire(true, targetIp, fwdPort, fwdToken, outChannel, lan, bindIp, listenMode, secret);
                    inWire = new WithdrawalWire(false, targetIp, revPort, revToken, inChannel, lan, bindIp, listenMode, secret);
                }
                else
                {
                    outChannel = revChannel;
                    inChannel = fwdChannel;
                    outWire = new WithdrawalWire(true, targetIp, revPort, revToken, outChannel, lan, bindIp, listenMode, secret);
                    inWire = new WithdrawalWire(false, targetIp, fwdPort, fwdToken, inChannel, lan, bindIp, listenMode, secret);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(fwdKey);
                CryptographicOperations.ZeroMemory(revKey);
            }
            BattleProbe.Start(log, host);
            log.LogInfo($"BATTLE100 READY role={(host ? "Host" : "Join")} mode={(lan ? "LanVpn" : "Loopback")} outPort={(host ? fwdPort : revPort)} inPort={(host ? revPort : fwdPort)}");
        }
        catch { Stop(); throw; }
    }

    internal static bool AcceptInvitation()
    {
        if (inWire == null || !inWire.Ready || outEncounter != Guid.Empty || BattleProbe.Encounter != Guid.Empty || inEncounter == Guid.Empty) return false;
        inConsent = inEncounter;
        inWire.Set(WithdrawalVerb.Request, inEncounter, "observe");
        log.LogInfo($"BATTLE100 OBSERVE encounter={inEncounter:N}");
        return true;
    }

    // Observing a friend's battle and volunteering one's own combatant are separate choices.
    internal static bool Volunteer()
    {
        if (inWire == null || !inWire.Ready || outEncounter != Guid.Empty || BattleProbe.Encounter != Guid.Empty ||
            inEncounter == Guid.Empty || inEncounter != inConsent || RemoteState == null) return false;
        string descriptor, loadout;
        try
        {
            descriptor = GuestCombatDescriptor.Local();
            loadout = GuestStarterLoadout.Local();
            if (string.IsNullOrEmpty(loadout)) loadout = WildLoadoutCapture.Local();
        }
        catch (Exception error)
        {
            log.LogInfo($"BATTLE100 volunteer descriptor unavailable {error.GetType().Name}: {error.Message}");
            return false;
        }
        if (!ValidDescriptor(descriptor)) return false;
        if (!string.IsNullOrEmpty(loadout) &&
            !((loadout.Length <= 950 && GuestStarterLoadout.Valid(loadout)) ||
              (loadout.Length <= WildLoadout.MaxLimit && WildLoadout.Valid(loadout)))) return false;
        inWire.Set(WithdrawalVerb.Request, inEncounter, "volunteer|" + descriptor +
            (string.IsNullOrEmpty(loadout) ? "" : "|" + loadout));
        log.LogInfo($"BATTLE100 VOLUNTEER encounter={inEncounter:N} descriptor={descriptor} loadout={(string.IsNullOrEmpty(loadout) ? "none" : loadout.Substring(0, Math.Min(3, loadout.Length)) + "len" + loadout.Length)}");
        return true;
    }

    private static bool ValidDescriptor(string value)
    {
        if (value == null || value.Length < 66 || value.Length > 75) return false;
        int split = value.IndexOf(':');
        if (split <= 0 || value.Length - split != 65 ||
            !int.TryParse(value.Substring(0, split), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int template) || template <= 0) return false;
        foreach (char c in value.Substring(split + 1))
            if (!(c >= 'A' && c <= 'F' || c >= '0' && c <= '9')) return false;
        return true;
    }

    private static void ResetOut()
    {
        outEncounter = outConsent = outApproved = Guid.Empty;
        outRevision = 0;
        outPrevious = null;
        VolunteerDescriptor = null;
        VolunteerLoadout = null;
        volunteerConflict = false;
        lastUnsupportedReason = null;
        outWire?.Clear();
    }

    private static void ResetIn()
    {
        inEncounter = inConsent = Guid.Empty;
        inRevision = 0;
        RemoteState = null;
        LastCompletedEncounter = Guid.Empty;
        LastCompletedState = null;
        LastCompletedRewards = null;
        inWire?.Clear();
    }

    private static void Reset()
    {
        ResetOut();
        ResetIn();
    }

    internal static void Tick()
    {
        if (outWire == null || inWire == null) return;
        try
        {
            long now = Environment.TickCount64;
            bool urgentOut = outConnected && (BattleProbe.Encounter != outEncounter || !string.Equals(BattleProbe.Latest, outPrevious, StringComparison.Ordinal));
            if (!urgentOut && now - lastPoll < 15) return;
            if (lastPoll == 0) log.LogInfo("BATTLE100 native frame pump active");
            lastPoll = now;
            outWire.Tick(outChannel);
            inWire.Tick(inChannel);
            if (outConnected != outWire.Ready)
            {
                ResetOut();
                outConnected = outWire.Ready;
                log.LogInfo($"BATTLE100 OUT-LINK ready={outConnected}");
            }
            if (inConnected != inWire.Ready)
            {
                ResetIn();
                inConnected = inWire.Ready;
                connected = inConnected;
                log.LogInfo($"BATTLE100 LINK ready={connected}");
            }
            if (outConnected) Publish();
            if (inConnected) Receive();
        }
        catch (Exception e)
        {
            log.LogError($"BATTLE100 link disabled {e.GetType().Name}: {e.Message}");
            Stop();
        }
    }

    private static void Publish()
    {
        Guid observed = BattleProbe.Encounter;
        if (observed != Guid.Empty && inEncounter != Guid.Empty)
            ResetIn();
        if (outEncounter != observed)
        {
            var ended = outEncounter;
            bool observing = outConsent == ended && ended != Guid.Empty;
            ResetOut();
            outEncounter = observed;
            if (outEncounter == Guid.Empty && ended != Guid.Empty)
            {
                var terminal = BattleProbe.CompletedEncounter == ended ? BattleProbe.CompletedState : null;
                var rewards = BattleProbe.CompletedEncounter == ended ? BattleProbe.CompletedRewards : null;
                string closed = "closed";
                if (observing && !string.IsNullOrEmpty(terminal))
                {
                    string withRewards = !string.IsNullOrEmpty(rewards) ? "end|" + terminal + "|r4|" + rewards : null;
                    if (withRewards != null && withRewards.Length <= 1900)
                        closed = withRewards;
                    else if (terminal.Length <= 1896)
                        closed = "end|" + terminal;
                }
                // Keep retransmitting the final native sample on the paired channel until
                // the next battle or disconnect, even when Complete and Leave share a frame.
                outWire.Set(WithdrawalVerb.Final, ended, closed);
            }
        }
        if (outEncounter == Guid.Empty) return;
        if (outWire.TryRead(out var reply) && reply.Verb == WithdrawalVerb.Request && reply.Receipt == outEncounter)
        {
            if (reply.Payload == "observe") outConsent = outEncounter;
            if (!volunteerConflict && outConsent == outEncounter && reply.Payload.StartsWith("volunteer|", StringComparison.Ordinal))
            {
                var parts = reply.Payload.Substring(10).Split('|');
                if (parts.Length > 2 || !ValidDescriptor(parts[0]) ||
                    (parts.Length == 2 &&
                     !((parts[1].Length <= 950 && GuestStarterLoadout.Valid(parts[1])) ||
                       (parts[1].Length <= WildLoadout.MaxLimit && WildLoadout.Valid(parts[1]))))) return;
                string descriptor = parts[0], loadout = parts.Length == 2 ? parts[1] : null;
                if (VolunteerDescriptor != descriptor || VolunteerLoadout != loadout)
                {
                    if (VolunteerDescriptor != null) volunteerConflict = true;
                    VolunteerDescriptor = volunteerConflict ? null : descriptor;
                    VolunteerLoadout = volunteerConflict ? null : loadout;
                    log.LogInfo($"BATTLE100 RECEIVED volunteer encounter={outEncounter:N} descriptor={VolunteerDescriptor ?? "conflict"}");
                }
            }
        }
        var state = BattleProbe.Latest;
        if (string.IsNullOrEmpty(state))
        {
            outPrevious = null;
            outWire.Set(WithdrawalVerb.Hold, outEncounter, "unavailable");
            return;
        }
        if (outConsent != outEncounter)
        {
            if (outApproved == outEncounter)
            {
                if (HasTerminalOutcome(state))
                {
                    outWire.Set(WithdrawalVerb.Hold, outEncounter, "ended");
                    return;
                }
                outWire.Set(WithdrawalVerb.Permit, outEncounter, "invite");
                return;
            }
            if (!SupportedInvitation(state, out var reason))
            {
                if (reason is "no-alive-enemies" or "already-terminal")
                    return;
                outWire.Set(WithdrawalVerb.Hold, outEncounter, "unsupported");
                if (lastUnsupportedReason != reason) { lastUnsupportedReason = reason; log.LogInfo($"BATTLE100 invitation withheld encounter={outEncounter:N} reason={reason}"); log.LogInfo($"BATTLE100 ENCOUNTER CLASS class=B reason={reason} {lastClassInfo}"); }
                return;
            }
            outApproved = outEncounter;
            if (lastUnsupportedReason != "class-a-logged") { lastUnsupportedReason = "class-a-logged"; log.LogInfo($"BATTLE100 ENCOUNTER CLASS class=A reason=allowlisted {lastClassInfo}"); }
            outWire.Set(WithdrawalVerb.Permit, outEncounter, "invite");
            return;
        }
        if (state != outPrevious)
        {
            outPrevious = state;
            outRevision++;
        }
        var payload = outRevision.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + state;
        if (payload.Length > 2048)
        {
            outWire.Set(WithdrawalVerb.Hold, outEncounter, "unrepresentable");
            return;
        }
        outWire.Set(WithdrawalVerb.Permit, outEncounter, payload);
    }

    private static bool HasTerminalOutcome(string state)
    {
        try
        {
            using var doc = JsonDocument.Parse(state);
            return doc.RootElement.TryGetProperty("outcome", out var o) &&
                   o.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(o.GetString());
        }
        catch { return false; }
    }

    internal static Func<int, bool> SameMapPeerCheck;
    internal static bool IsPeerOnSameMap(int rmap) => SameMapPeerCheck == null || SameMapPeerCheck(rmap);

    private static string lastClassInfo = "map=? rmap=? template=?";
    private static bool SupportedInvitation(string state, out string reason)
    {
        reason = "invalid-snapshot";
        lastClassInfo = "map=? rmap=? template=?";
        try
        {
            using var doc = JsonDocument.Parse(state);
            var root = doc.RootElement;
            if (root.TryGetProperty("outcome", out var outcomeEl) &&
                outcomeEl.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(outcomeEl.GetString()))
            {
                reason = "already-terminal";
                return false;
            }
            int map = root.GetProperty("map").GetInt32();
            // "map" is the battle arena id; wild scoping uses the latched roaming map "rmap".
            int rmap = root.TryGetProperty("rmap", out var rmapValue) ? rmapValue.GetInt32() : 0;
            int mode = root.TryGetProperty("mode", out var modeValue) ? modeValue.GetInt32() : 0;
            if (root.GetProperty("story").GetBoolean()) { reason = "story-battle"; return false; }
            var actors = root.GetProperty("actors");
            if (actors.ValueKind != JsonValueKind.Array) { reason = "missing-actors"; return false; }
            int actorCount = actors.GetArrayLength();
            if (actorCount < 2 || actorCount > 12) { reason = "unsupported-actor-count-" + actorCount; return false; }
            int aliveEnemies = 0;
            bool friendlyDuel = root.GetProperty("friendly").GetBoolean();
            // v37+v40: Generalize wild/roaming co-op battles to ALL standard roaming maps (excluding World Map,
            // story battles, and duel mode) AND enforce strict same-map peer presence before inviting.
            bool wildScope = CoopMapPolicy.IsCoopBattleAllowed(rmap, false, false, mode);
            if (wildScope && !IsPeerOnSameMap(rmap))
            {
                reason = "peer-different-map";
                return false;
            }
            foreach (var row in actors.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 16) continue;
                if (row[2].GetInt32() != 1 || row[15].GetInt32() != 1) continue;
                int template = row[1].GetInt32();
                lastClassInfo = $"map={map} rmap={rmap} mode={mode} template={template}";
                aliveEnemies++;
                if (wildScope)
                {
                    if (!WildEncounter.Supported(rmap, template, false, mode, out var wildReason))
                    {
                        reason = wildReason ?? "unsupported-map-or-wild-enemy";
                        return false;
                    }
                }
                else if (friendlyDuel)
                {
                    int expected = map == 20310 ? 20047 : map == 20507 ? 20841 : 0;
                    if (expected == 0 || template != expected || aliveEnemies > 1)
                    {
                        reason = "unsupported-friendly-map-or-resident";
                        return false;
                    }
                }
                else
                {
                    reason = "unsupported-map-or-wild-enemy";
                    return false;
                }
            }
            if (aliveEnemies > 0) { reason = null; return true; }
            reason = "no-alive-enemies";
            return false;
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is KeyNotFoundException || e is FormatException)
        { reason = "invalid-snapshot:" + e.GetType().Name; return false; }
    }

    private static void Receive()
    {
        if (!inWire.TryRead(out var message)) return;
        // Tie-break: if this peer is already in its own native battle, ignore incoming peer invitations
        // without disturbing local Authority state.
        if (BattleProbe.Encounter != Guid.Empty || outEncounter != Guid.Empty) return;
        if (message.Verb == WithdrawalVerb.Permit && message.Payload == "invite")
        {
            if (inEncounter != message.Receipt)
            {
                ResetIn();
                inEncounter = message.Receipt;
                log.LogInfo($"BATTLE100 INVITE encounter={inEncounter:N} observeKey={ObserveKeyLabel}");
            }
            return;
        }
        if (message.Receipt != inEncounter) return;
        if (message.Verb == WithdrawalVerb.Final)
        {
            Guid finishedEncounter = inEncounter;
            string terminal = null;
            string rewards = null;
            if (inConsent == inEncounter && message.Payload.StartsWith("end|", StringComparison.Ordinal))
            {
                int r4Idx = message.Payload.IndexOf("|r4|", 4, StringComparison.Ordinal);
                if (r4Idx >= 4)
                {
                    terminal = message.Payload.Substring(4, r4Idx - 4);
                    rewards = message.Payload.Substring(r4Idx + 4);
                }
                else
                {
                    terminal = message.Payload.Substring(4);
                }
            }
            log.LogInfo($"BATTLE100 CLOSED encounter={finishedEncounter:N} native={terminal ?? "unobserved"}");
            ResetIn();
            LastCompletedEncounter = terminal != null ? finishedEncounter : Guid.Empty;
            LastCompletedState = terminal;
            LastCompletedRewards = rewards;
            return;
        }
        if (message.Verb == WithdrawalVerb.Hold) { RemoteState = null; return; }
        if (message.Verb != WithdrawalVerb.Permit || inConsent != inEncounter) return;
        int split = message.Payload.IndexOf('|');
        if (split <= 0 || !long.TryParse(message.Payload.Substring(0, split), out long sequence) || sequence <= inRevision) return;
        inRevision = sequence;
        RemoteState = message.Payload.Substring(split + 1);
        log.LogInfo($"BATTLE100 REMOTE encounter={inEncounter:N} revision={inRevision} native={RemoteState}");
    }

    internal static void Stop()
    {
        Reset();
        outConnected = inConnected = connected = false;
        outWire?.Dispose();
        outWire = null;
        inWire?.Dispose();
        inWire = null;
        lastPoll = 0;
        BattleProbe.Stop();
    }
}
