#nullable enable
// The unchanged v2 connection negotiates the catalog in its optional extension slot.
global using DoorTarget = HerosAdventureCoop.Net.PickupSet;
global using DoorFrame = HerosAdventureCoop.Net.PickupFrame;
global using DoorChannel = HerosAdventureCoop.Net.PickupRouter;

using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HerosAdventureCoop.Net;

internal sealed record PickupTarget(int Map, int Building, int Item, int Quantity, int X, int Y, int Z, int Reach, string Campaign)
{
    internal static string CampaignId(string token)
    {
        if (!UdpWire.ValidToken(token)) throw new ArgumentException("Expected the paired session token.");
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token.ToLowerInvariant()))).ToLowerInvariant();
    }
    internal string Descriptor => FormattableString.Invariant($"{Map}/{Building}/{Item}/{Quantity}/{X}/{Y}/{Z}/{Reach}");
    internal bool InReach(GridPosition position) => position.Map == Map && position.Z == Z &&
        Math.Abs((long)position.X-X) + Math.Abs((long)position.Y-Y) <= Reach;
}

internal enum PickupPhase { Free, Reserved, Collected }
internal readonly record struct PickupRecord(PickupPhase Phase,int Winner,long Receipt)
{
    internal static PickupRecord Free => new(PickupPhase.Free,-1,0);
    internal bool Valid => this == Free ||
        (Phase is PickupPhase.Reserved or PickupPhase.Collected && Winner is 0 or 1 && Receipt > 0);
}

internal interface IPickupAuthority
{
    PickupRecord? ReadHost();
    PickupRecord? Reserve(int actor,long requestId,GridPosition local,GridPosition remote);
    // Reserved permits a verified native grant, Collected only rechecks an existing receipt.
    bool GrantOnce(PickupRecord claim,GridPosition local,GridPosition remote);
    bool Confirm(PickupRecord reservation);
    bool MarkEmptyOnce(PickupRecord committed);
}

// One D field describes one catalog object after exact catalog negotiation.
// N=native readiness; P/W/R=phase/winner/transaction; I=request or answered
// ID; A=0/no reply,1/accepted,2/rejected; G/L=receipt and locally applied
// kind (1 winner, 2 loser). The envelope already identifies the sender.
internal readonly record struct PickupFrame(int M,int B,int T,int Q,int P,int W,long R,long I,int A,bool N,long G,int L)
{
    private static readonly string[] Numbers={"M","B","T","Q","P","W","R","I","A","G","L"};
    internal static bool Shape(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return false;
        foreach (var key in Numbers)
            if (!v.TryGetProperty(key,out var n) || n.ValueKind!=JsonValueKind.Number || !n.TryGetInt64(out _)) return false;
        return v.TryGetProperty("N",out var nReady) && nReady.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }
    internal PickupRecord Record => new((PickupPhase)P,W,R);
    internal bool Valid(bool fromHost,PickupTarget target)
    {
        if (M!=target.Map || B!=target.Building || T!=target.Item || Q!=target.Quantity || I<0 ||
            A is <0 or >2 || L is <0 or >2 || G<0 || (G==0)!=(L==0)) return false;
        // A guest without a first snapshot can still announce native readiness.
        bool unknown=P==-1 && W==-1 && R==0 && !fromHost;
        if (!unknown && !Record.Valid) return false;
        if (G!=0 && (G!=R || L==1 && W!=(fromHost?0:1) ||
            L==2 && (P!=(int)PickupPhase.Collected || W==(fromHost?0:1)))) return false;
        return fromHost ? (I==0)==(A==0) : A==0 && (!unknown || I==0);
    }
}

internal sealed class PickupChannel
{
    private readonly record struct Request(long Id,int Actor,long Arrival,bool Eligible);
    private readonly object gate=new();
    private readonly bool host;
    private readonly Stopwatch clock;
    internal PickupTarget Target { get; }
    private string session="", lastEvent="waiting";
    private long he,je,generation,localAt,remoteAt,payloadAt,scope,arrival,nextId,completed;
    private long localReceipt,peerReceipt,retryAt;
    private int localKind,peerKind,outcome;
    private GridPosition? local,remote;
    private bool ready,peerReady,hostReadable;
    private PickupRecord? state;
    private Request? own,guest;
    private bool Live => session.Length!=0 && local?.Map==Target.Map && remote?.Map==Target.Map &&
        clock.ElapsedMilliseconds-localAt<3000 && clock.ElapsedMilliseconds-remoteAt<3000;
    internal bool Negotiated { get { lock(gate) return Live; } }
    internal bool Pending { get { lock(gate) return Live && own.HasValue; } }
    internal PickupRecord? KnownState { get { lock(gate) return Live && hostReadable ? state : null; } }
    internal string LastEvent { get { lock(gate) return lastEvent; } }

    internal PickupChannel(bool host,PickupTarget target,Stopwatch clock)
    {
        if (target.Map<=0 || target.Building<=0 || target.Item<=0 || target.Quantity<=0 ||
            !new GridPosition(target.Map,target.X,target.Y,target.Z).Valid || target.Reach is <1 or >2 ||
            target.Campaign?.Length!=64 || !Array.TrueForAll(target.Campaign.ToCharArray(),Uri.IsHexDigit))
            throw new ArgumentException("Invalid collectible descriptor or campaign digest.");
        this.host=host; Target=target; this.clock=clock;
    }
    internal void Position(GridPosition? position,long localGeneration,long now)
    {
        lock(gate)
        {
            if (generation!=localGeneration){ Reset();generation=localGeneration; }
            local=position;localAt=now;
        }
    }
    internal void Lost(){ lock(gate) Reset(); }
    private void Reset()
    {
        ++scope;session="";remote=null;own=guest=null;state=null;
        ready=peerReady=hostReadable=false;nextId=completed=arrival=localReceipt=peerReceipt=retryAt=payloadAt=0;
        localKind=peerKind=outcome=0;lastEvent="no peer";
    }
    // Reject phase rollback and divergent awards even on an otherwise newer packet.
    private bool Observe(PickupRecord record)
    {
        if (!record.Valid || state is PickupRecord old && (record.Phase<old.Phase ||
            old.Phase!=PickupPhase.Free && (record.Receipt!=old.Receipt || record.Winner!=old.Winner))) return false;
        if (state!=record)
        {
            retryAt=0;lastEvent=$"state phase={record.Phase} winner={record.Winner} receipt={record.Receipt}";
        }
        state=record;
        return true;
    }
    internal void Receive(string nonce,long hostEpoch,long joinEpoch,long localGeneration,GridPosition? peer,
        PickupFrame? payload,long now,bool otherObject=false)
    {
        lock(gate)
        {
            if(generation!=localGeneration) return;
            if(session!=nonce || he!=hostEpoch || je!=joinEpoch)
            { Reset();session=nonce;he=hostEpoch;je=joinEpoch; }
            remote=peer;remoteAt=now;
            if(!Live){ own=guest=null;ready=peerReady=false;return; }
            // Another registered object has its turn on the wire. Its proof, readiness,
            // and acknowledgement must never be consumed by this object's transaction.
            if(otherObject && now-payloadAt<3000)return;
            peerReady=false;peerReceipt=0;peerKind=0;
            if(payload is not PickupFrame f || !f.Valid(!host,Target)){if(!host)hostReadable=false;return;}
            if(!host)
            {
                if(!Observe(f.Record)){hostReadable=false;return;}
                hostReadable=true;
                if(own is Request pending && f.I==pending.Id)
                {
                    own=null;
                    lastEvent=$"reply id={f.I} accepted={f.A==1} receipt={f.R}";
                }
            }
            payloadAt=now;peerReady=f.N;
            peerReceipt=f.G;peerKind=f.L;
            if(host && f.I>0 && f.I==completed+1 && !guest.HasValue)
            {
                bool eligible=ready && peerReady && hostReadable && state==PickupRecord.Free &&
                    f.Record==PickupRecord.Free && Target.InReach(peer!.Value);
                guest=new Request(f.I,1,++arrival,eligible);
            }
        }
    }

    internal PickupFrame? ToSend(string nonce,long hostEpoch,long joinEpoch)
    {
        lock(gate)
        {
            if(!Live || nonce!=session || he!=hostEpoch || je!=joinEpoch || host && !hostReadable) return null;
            long receipt=state?.Receipt ?? 0;
            bool hasProof=localReceipt!=0 && receipt==localReceipt;
            return new PickupFrame(Target.Map,Target.Building,Target.Item,Target.Quantity,
                state.HasValue?(int)state.Value.Phase:-1,state?.Winner??-1,receipt,
                host?completed:own?.Id??0,host?outcome:0,ready,hasProof?localReceipt:0,hasProof?localKind:0);
        }
    }
    internal bool TryRequest()
    {
        lock(gate)
        {
            if(!Live || !hostReadable || !ready || !peerReady || !Target.InReach(local!.Value)) return false;
            int actor=host?0:1;
            // A second genuine click may refresh the controller's native context
            // for its durable reservation after a restart. No new award or ID.
            if(state is {Phase:PickupPhase.Reserved} r && r.Winner==actor){retryAt=0;return true;}
            if(state!=PickupRecord.Free || own.HasValue) return false;
            own=new Request(++nextId,actor,++arrival,true);
            lastEvent=$"request actor={actor} id={nextId}";
            return true;
        }
    }

    // Only call from the game's main thread. The monitor pins the authenticated
    // network view during callbacks; callbacks must not wait on the socket.
    internal void Pump(bool nativeReady,IPickupAuthority adapter)
    {
        lock(gate)
        {
            ready=nativeReady && Live;
            if(!Live) return;
            long activeScope=scope;
            if(host)
            {
                var persisted=adapter.ReadHost();
                if(scope!=activeScope)return;
                hostReadable=persisted is PickupRecord record && Observe(record);
                if(!hostReadable)return;
                var a=own;var b=guest;
                own=guest=null;
                if(a.HasValue && b.HasValue && a.Value.Arrival>b.Value.Arrival){(a,b)=(b,a);}
                if(a.HasValue) Process(a.Value,adapter,activeScope);
                if(scope!=activeScope)return;
                if(b.HasValue) Process(b.Value,adapter,activeScope);
            }
            if(scope!=activeScope || !hostReadable || state is not PickupRecord current || current.Phase==PickupPhase.Free) return;
            int me=host?0:1;
            bool verifyOnly=current.Phase==PickupPhase.Collected;
            if(current.Winner==me && localReceipt!=current.Receipt && ready && peerReady &&
                (verifyOnly || Target.InReach(local!.Value)) && RetryDue())
            {
                if(adapter.GrantOnce(current,local!.Value,remote!.Value) && scope==activeScope)
                {
                    localReceipt=current.Receipt;localKind=1;
                    lastEvent=$"winner granted actor={me} receipt={current.Receipt}";
                }
            }
            if(scope!=activeScope)return;
            bool winnerProved=current.Winner==me ? localReceipt==current.Receipt && localKind==1 :
                peerReceipt==current.Receipt && peerKind==1;
            if(host && current.Phase==PickupPhase.Reserved && winnerProved)
            {
                if(adapter.Confirm(current) && scope==activeScope &&
                    adapter.ReadHost() is PickupRecord committed && committed==current with {Phase=PickupPhase.Collected} &&
                    scope==activeScope && Observe(committed)) current=committed;
            }
            if(scope!=activeScope)return;
            if(current.Phase==PickupPhase.Collected && current.Winner!=me && localReceipt!=current.Receipt &&
                ready && RetryDue() && adapter.MarkEmptyOnce(current) && scope==activeScope)
            {
                localReceipt=current.Receipt;localKind=2;
                lastEvent=$"loser marked actor={me} receipt={current.Receipt}";
            }
        }
    }
    private bool RetryDue()
    {
        if(clock.ElapsedMilliseconds<retryAt)return false;
        retryAt=clock.ElapsedMilliseconds+300;
        return true;
    }
    private void Process(Request request,IPickupAuthority adapter,long activeScope)
    {
        bool accepted=false;
        var position=request.Actor==0?local!.Value:remote!.Value;
        if(request.Eligible && hostReadable && state==PickupRecord.Free && ready && peerReady && Target.InReach(position))
        {
            var reserved=adapter.Reserve(request.Actor,request.Id,local!.Value,remote!.Value);
            if(scope!=activeScope)return;
            var check=adapter.ReadHost();
            if(scope!=activeScope)return;
            hostReadable=check is PickupRecord record && Observe(record);
            accepted=hostReadable && reserved==check && check is {Phase:PickupPhase.Reserved} award && award.Winner==request.Actor;
        }
        if(request.Actor==1){completed=request.Id;outcome=accepted?1:2;}
        lastEvent=$"host decision actor={request.Actor} id={request.Id} accepted={accepted} receipt={state?.Receipt}";
    }
}
