using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HerosAdventureCoop.Stash;

namespace HerosAdventureCoop.Battle;

internal static class BoundTurnSample
{
    // A published sample is allowed to lag the native main-thread turn. In particular
    // ActorInAction legitimately becomes null between fighters. It cannot authorize input.
    internal static bool Matches(string json, int map, int unit, int template, int team, int x, int y, int hp, int ep)
    {
        if (string.IsNullOrEmpty(json) || json.Length>1050) return false;
        static bool Number(JsonElement e,int n) => e.ValueKind==JsonValueKind.Number && e.TryGetInt32(out int v) && v==n;
        try
        {
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("v",out var version) || !Number(version,1) ||
                !root.TryGetProperty("turn",out var turn) || !Number(turn,unit) ||
                !root.TryGetProperty("map",out var mapId) || !Number(mapId,map) ||
                !root.TryGetProperty("outcome",out var outcome) || outcome.ValueKind!=JsonValueKind.Null ||
                !root.TryGetProperty("actors",out var actors) || actors.ValueKind!=JsonValueKind.Array || actors.GetArrayLength()!=3)
                return false;
            int matches=0;
            foreach(var row in actors.EnumerateArray())
            {
                if(row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=16) return false;
                foreach(var value in row.EnumerateArray())
                    if(value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out _)) return false;
                if(!Number(row[0],unit)) continue;
                if(++matches!=1 || !Number(row[1],template) || !Number(row[2],team) || !Number(row[3],0) ||
                    !Number(row[4],x) || !Number(row[5],y) || !Number(row[6],hp) || !Number(row[8],ep) || !Number(row[15],1))
                    return false;
            }
            return matches==1;
        }
        catch(JsonException){return false;}
    }
}

// Handles identify distinct live battle actors, independent of persistent character/template IDs.
// The native adapter must independently verify provenance, owner and temporary allied membership.
internal readonly record struct DefenceBinding(int HostUnit, int Unit, long Activation, string NativeDigest,
    bool TemporaryAlliedActor, bool RecipientBound)
{
    internal bool Valid => TemporaryAlliedActor && RecipientBound && HostUnit > 0 && Unit > 0 &&
        Unit != HostUnit && Activation > 0 && NativeDigest != null && NativeDigest.Length == 64 &&
        Array.TrueForAll(NativeDigest.ToCharArray(), c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}

internal enum DefenceState { Inactive, Offered, Requested, Applying, Confirmed, Held }

// One stock Rest choice per disposable encounter. This separate channel cannot execute
// arbitrary skills, choose targets, alter formations or write party, inventory or story state.
internal sealed class DefenceChannel : IDisposable
{
    private readonly WithdrawalWire wire;
    private readonly bool host;
    private readonly Guid channel;
    private bool connected;
    private Guid encounter;
    private DefenceBinding? binding;
    private long revision;
    private string ticket;
    internal DefenceState State { get; private set; }
    internal Guid Encounter => encounter;
    internal long Revision => revision;
    internal string Ticket => ticket;

    internal DefenceChannel(bool host, string ipv4, int dedicatedPort, string token)
    {
        this.host = host;
        using var mac = new HMACSHA256(Convert.FromHexString(token));
        var secret = mac.ComputeHash(Encoding.ASCII.GetBytes("Hero/stock-battle-exit-wait/0.10.0"));
        try
        {
            channel = new Guid(secret.AsSpan(16, 16));
            wire = new WithdrawalWire(host, ipv4, dedicatedPort, Convert.ToHexString(secret.AsSpan(0, 16)), channel);
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private void Reset(Guid id)
    {
        encounter = id;
        revision = 0;
        ticket = null;
        binding = null;
        State = DefenceState.Inactive;
        wire.Clear();
    }

    private bool Connect()
    {
        wire.Tick(channel);
        if (connected && !wire.Ready)
        {
            wire.Clear();
            if (host && encounter != Guid.Empty)
            {
                if (State != DefenceState.Confirmed) State = DefenceState.Held;
            }
            else Reset(Guid.Empty);
        }
        connected = wire.Ready;
        return connected;
    }

    internal void HostTick(Guid id, DefenceBinding? proof, Func<DefenceBinding, bool> nativeLegal,
        Action<DefenceBinding> dispatch, Func<DefenceBinding, bool> nativeConfirmed)
    {
        if (!host) throw new InvalidOperationException("Host tick requires Host channel");
        if (encounter != id) Reset(id);
        if (!Connect() || id == Guid.Empty) return;
        if (State == DefenceState.Applying)
        {
            try
            {
                if (nativeConfirmed != null && nativeConfirmed(binding.Value)) State = DefenceState.Confirmed;
            }
            catch { State = DefenceState.Held; throw; }
        }
        if (State is DefenceState.Held or DefenceState.Confirmed or DefenceState.Applying)
        {
            PublishState();
            return;
        }
        if (!proof.HasValue || !proof.Value.Valid || nativeLegal == null || dispatch == null || nativeConfirmed == null)
        {
            binding = null;
            ticket = null;
            State = DefenceState.Inactive;
            wire.Set(WithdrawalVerb.Hold, id, "unbound");
            return;
        }
        if (binding != proof)
        {
            binding = proof;
            revision = checked(revision + 1);
            var p = proof.Value;
            ticket = FormattableString.Invariant($"{Guid.NewGuid():N}|{revision}|{p.Unit}|{p.Activation}|{p.NativeDigest}");
            State = DefenceState.Offered;
        }
        if (wire.TryRead(out var msg) && msg.Verb == WithdrawalVerb.Request && msg.Receipt == id &&
            msg.Payload == "battle-exit-wait|" + ticket)
        {
            // Reserve first. A native exception can follow an applied native effect.
            State = DefenceState.Held;
            try
            {
                if (nativeLegal(binding.Value))
                {
                    State = DefenceState.Applying;
                    dispatch(binding.Value);
                }
            }
            catch { State = DefenceState.Held; throw; }
        }
        PublishState();
    }

    private void PublishState()
    {
        switch (State)
        {
            case DefenceState.Offered: wire.Set(WithdrawalVerb.Permit, encounter, "offer|" + ticket); break;
            case DefenceState.Applying: wire.Set(WithdrawalVerb.Permit, encounter, "applying|" + ticket); break;
            case DefenceState.Confirmed: wire.Set(WithdrawalVerb.Final, encounter, "confirmed|" + ticket); break;
            case DefenceState.Held: wire.Set(WithdrawalVerb.Hold, encounter, "held"); break;
        }
    }

    internal void JoinTick(Guid voluntarilyAcceptedEncounter)
    {
        if (host) throw new InvalidOperationException("Join tick requires Join channel");
        if (encounter != voluntarilyAcceptedEncounter) Reset(voluntarilyAcceptedEncounter);
        if (!Connect() || encounter == Guid.Empty || !wire.TryRead(out var m) || m.Receipt != encounter) return;
        if (m.Verb == WithdrawalVerb.Hold)
        {
            wire.Clear();
            ticket = null;
            State = m.Payload == "held" ? DefenceState.Held : DefenceState.Inactive;
            return;
        }
        var split = m.Payload.IndexOf('|');
        if (split <= 0) return;
        var verb = m.Payload.Substring(0, split);
        var incoming = m.Payload.Substring(split + 1);
        if (verb == "offer" && m.Verb == WithdrawalVerb.Permit && TryTicket(incoming, out long next) &&
            next > revision && State is not (DefenceState.Confirmed or DefenceState.Held))
        {
            wire.Clear();
            revision = next;
            ticket = incoming;
            State = DefenceState.Offered;
        }
        else if (ticket == incoming && State is (DefenceState.Requested or DefenceState.Applying))
        {
            if (verb == "applying" && m.Verb == WithdrawalVerb.Permit) State = DefenceState.Applying;
            if (verb == "confirmed" && m.Verb == WithdrawalVerb.Final)
            {
                State = DefenceState.Confirmed;
                wire.Clear();
            }
        }
    }

    private static bool TryTicket(string value, out long rev)
    {
        rev = 0;
        var fields = value.Split('|');
        return fields.Length == 5 && Guid.TryParseExact(fields[0], "N", out var nonce) && nonce != Guid.Empty &&
            long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out rev) && rev > 0 &&
            int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var unit) && unit > 0 &&
            long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var turn) && turn > 0 &&
            fields[4].Length == 64 && Array.TrueForAll(fields[4].ToCharArray(), c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    }

    internal bool RequestRest()
    {
        if (host || !connected || encounter == Guid.Empty || State != DefenceState.Offered) return false;
        State = DefenceState.Requested;
        wire.Set(WithdrawalVerb.Request, encounter, "battle-exit-wait|" + ticket);
        return true;
    }

    public void Dispose() => wire.Dispose();
}
