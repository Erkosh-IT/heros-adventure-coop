#nullable enable
using System;
using System.Diagnostics;
using System.Text.Json;

namespace HerosAdventureCoop.Net;

internal sealed record DoorTarget(int Map, int Building, int Door, int X, int Y, int Z, int Reach)
{
    internal string Capability => FormattableString.Invariant($"door1/{Map}/{Building}/{Door}/{X}/{Y}/{Z}/{Reach}");
    internal bool InReach(GridPosition position) => position.Map == Map && position.Z == Z &&
        Math.Abs((long)position.X - X) + Math.Abs((long)position.Y - Y) <= Reach;
}

internal readonly record struct DoorOperation(int Actor, bool Desired, bool Replica, long RequestId,
    long Revision, GridPosition Local, GridPosition Remote);

// M,B,T identify the target. R is the expected or authoritative revision.
// I is a request ID on reports and its acknowledgement on snapshots. G is the
// last confirmed replica revision. A=0 heartbeat, 1 accepted, 2 rejected.
internal readonly record struct DoorFrame(int M, int B, int T, long R, long I, bool O, int A, long G, int By)
{
    internal static bool Shape(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return false;
        foreach (var key in new[] { "M","B","T","R","I","A","G","By" })
            if (!v.TryGetProperty(key, out var n) || n.ValueKind != JsonValueKind.Number || !n.TryGetInt64(out _)) return false;
        return v.TryGetProperty("O", out var b) && b.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }
}

// Single-target stop-and-wait protocol carried on authenticated v2 movement
// heartbeats. Network code only replaces bounded samples; Pump owns native calls.
internal sealed class DoorChannel
{
    private const int LeaseMs = 3000;
    private readonly record struct Intent(long Id, long Revision, bool Open, int Actor);
    private readonly object gate = new();
    private readonly bool host;
    private readonly Stopwatch clock;
    internal DoorTarget Target { get; }
    private string session = "";
    private long hostEpoch, joinEpoch, localGeneration, localAt, remoteAt;
    private GridPosition? local, remote;
    private Intent? intent, guestIntent;
    private long localId, completed, revision, applied, peerApplied;
    private int outcome, author;
    private bool open, nativeReady;
    private long retryAt;
    private string lastEvent = "waiting";

    internal DoorChannel(bool host, DoorTarget target, Stopwatch clock)
    {
        if (target.Map <= 0 || target.Building <= 0 || target.Door <= 0 || target.Reach is < 1 or > 16)
            throw new ArgumentException("Invalid door allowlist.");
        this.host=host; Target=target; this.clock=clock;
    }

    private bool Live => session.Length > 0 && local?.Map == Target.Map && remote?.Map == Target.Map &&
        clock.ElapsedMilliseconds - localAt < LeaseMs && clock.ElapsedMilliseconds - remoteAt < LeaseMs;
    internal bool Negotiated { get { lock(gate) return Live; } }
    internal bool? KnownOpen { get { lock(gate) return Live && revision > 0 ? open : null; } }
    internal long Revision { get { lock(gate) return Live ? revision : 0; } }
    internal bool Pending { get { lock(gate) return Live && intent.HasValue; } }
    internal string LastEvent { get { lock(gate) return lastEvent; } }

    internal void Position(GridPosition? position, long generation, long now)
    {
        lock(gate)
        {
            if (localGeneration != generation)
            {
                ResetPeer();
                localGeneration=generation;
            }
            local=position; localAt=now;
        }
    }

    internal void Lost() { lock(gate) ResetPeer(); }

    private void ResetPeer()
    {
        session=""; remote=null; intent=null; guestIntent=null;
        localId=completed=applied=peerApplied=0;
        outcome=0; nativeReady=false; retryAt=0; lastEvent="no peer";
        if (!host) revision=0;
    }

    internal void Receive(string nonce, long he, long je, long generation, GridPosition? peer,
        DoorFrame? payload, long now)
    {
        lock(gate)
        {
            if (generation != localGeneration) return;
            if (session != nonce || hostEpoch != he || joinEpoch != je)
            {
                ResetPeer();
                session=nonce; hostEpoch=he; joinEpoch=je;
            }
            remote=peer; remoteAt=now;
            if (!Live)
            {
                intent=null; guestIntent=null; nativeReady=false;
                return;
            }
            if (!host && payload == null)
            {
                // Authority is unable to read its native target (e.g. loading a scene).
                nativeReady=false; applied=0; revision=0;
                return;
            }
            if (payload is not DoorFrame f || f.M != Target.Map || f.B != Target.Building || f.T != Target.Door ||
                f.I < 0 || f.R < 0 || f.G < 0) return;
            if (host)
            {
                if (f.A != 0 || f.By != 1 || f.G > revision) return;
                peerApplied=f.G;
                if (f.I == 0 || f.I != completed+1 || guestIntent.HasValue) return;
                guestIntent=new Intent(f.I,f.R,f.O,1);
            }
            else
            {
                if (f.R < 1 || f.R < revision || f.By is < 0 or > 1 || f.A is < 0 or > 2 || f.G != 0 ||
                    (f.I == 0) != (f.A == 0) || (f.R == revision && f.O != open)) return;
                if (f.R != revision) { nativeReady=false; retryAt=0; }
                revision=f.R; open=f.O; author=f.By;
                if (intent is Intent pending && f.I == pending.Id)
                {
                    intent=null;
                    lastEvent=$"reply id={f.I} accepted={f.A == 1} revision={revision}";
                }
            }
        }
    }

    internal DoorFrame? ToSend(string nonce, long he, long je)
    {
        lock(gate)
        {
            if (!Live || session != nonce || hostEpoch != he || joinEpoch != je) return null;
            if (host)
                return revision == 0 || !nativeReady ? null :
                    new DoorFrame(Target.Map,Target.Building,Target.Door,revision,completed,open,outcome,0,author);
            return new DoorFrame(Target.Map,Target.Building,Target.Door,intent?.Revision ?? 0,intent?.Id ?? 0,
                intent?.Open ?? false,0,applied,1);
        }
    }

    internal bool TryRequest(bool desired)
    {
        lock(gate)
        {
            if (!Live || !nativeReady || revision == 0 || intent.HasValue || !Target.InReach(local!.Value) ||
                (host ? peerApplied : applied) != revision) return false;
            intent=new Intent(++localId,revision,desired,host ? 0 : 1);
            lastEvent=$"request actor={intent.Value.Actor} id={localId} base={revision} desired={desired}";
            return true;
        }
    }

    // Main-thread adapter reads the native bit immediately before Pump. apply
    // must revalidate the allowlist and gameplay conditions and verify its result.
    internal void Pump(bool? observedOpen, Func<DoorOperation,bool> apply)
    {
        lock(gate)
        {
            if (!Live || !observedOpen.HasValue)
            {
                nativeReady=false; applied=0;
                if (host && guestIntent is Intent unavailable)
                {
                    completed=unavailable.Id; outcome=2; guestIntent=null;
                    lastEvent=$"host rejected id={completed} unavailable";
                }
                if (host) intent=null;
                return;
            }
            if (!host)
            {
                if (revision == 0) return;
                if (observedOpen == open)
                {
                    applied=revision; nativeReady=true;
                    return;
                }
                nativeReady=false; applied=0;
                if (clock.ElapsedMilliseconds < retryAt) return;
                retryAt=clock.ElapsedMilliseconds+300;
                if (apply(new DoorOperation(author,open,true,0,revision,local!.Value,remote!.Value)))
                {
                    applied=revision; nativeReady=true;
                    lastEvent=$"replicated actor={author} revision={revision} open={open}";
                }
                return;
            }
            if (revision == 0 || open != observedOpen.Value)
            {
                open=observedOpen.Value; ++revision; author=0;
                lastEvent=$"host observed revision={revision} open={open}";
            }
            nativeReady=true;
            if (guestIntent is Intent g)
            {
                bool accepted=Commit(g,apply);
                completed=g.Id; outcome=accepted ? 1 : 2; guestIntent=null;
            }
            if (intent is Intent h)
            {
                Commit(h,apply);
                intent=null;
            }
        }
    }

    private bool Commit(Intent request,Func<DoorOperation,bool> apply)
    {
        var who=request.Actor==0 ? local!.Value : remote!.Value;
        bool valid=request.Revision==revision && peerApplied==revision && Target.InReach(who);
        if (valid && open!=request.Open)
        {
            valid=apply(new DoorOperation(request.Actor,request.Open,false,request.Id,revision+1,local!.Value,remote!.Value));
            if (valid) { ++revision; open=request.Open; author=request.Actor; }
        }
        lastEvent=$"host result actor={request.Actor} id={request.Id} accepted={valid} revision={revision} open={open}";
        return valid;
    }
}
