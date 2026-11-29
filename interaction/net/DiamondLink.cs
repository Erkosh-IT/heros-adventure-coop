#nullable enable
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace HerosAdventureCoop.Net;

internal readonly record struct GridPosition(int Map, int X, int Y, int Z)
{
    internal bool Valid => Map > 0 && X is >= short.MinValue and <= short.MaxValue &&
        Y is >= short.MinValue and <= short.MaxValue && Z is >= short.MinValue and <= short.MaxValue;
}

// V1's four scripted steps describe the fixture courtyard, not the game's grid.
// V2 carries a committed position, preserves the V1 UDP/JSON limits and uses
// the same host epoch and monotonic input/snapshot acceptance rules.
internal readonly record struct Packet(int Version, string Token, int Kind, string Client,
    string Session, int Actor, long Sequence, long Epoch, long LocalEpoch, GridPosition? Position,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Cap = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] DoorFrame? D = null);

internal sealed class DiamondLink : IDisposable
{
    private const int Hello = 1, Welcome = 2, Report = 3, Snapshot = 4;
    private const int TimeoutMs = 3000, SendIntervalMs = 100;
    private readonly record struct Sample(GridPosition? Position, long Generation, long Timestamp);

    // A bounded one-message queue. Intermediate movement samples are replaceable.
    private sealed class Latest
    {
        private Sample? slot;
        internal void Put(Sample value) { lock (this) slot = value; }
        internal void Drain(ref Sample value)
        {
            lock (this)
            {
                if (slot is Sample newest) value = newest;
                slot = null;
            }
        }
    }

    private readonly Latest outbound = new(), inbound = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Thread worker;
    private readonly UdpClient socket;
    private readonly bool host;
    private readonly string token;
    private readonly IPEndPoint address;
    private volatile bool stopped;
    private volatile string? fault;
    internal string? Fault => fault;
    internal DoorChannel? Door { get; }
    private bool doorNegotiated;

    // Main-thread state. Generation changes even when A -> B -> A is coalesced
    // to a single outbound datagram.
    private Sample published = new(null, 1, 0), displayed;

    // The following fields belong exclusively to the socket worker.
    private Sample local = new(null, 1, 0);
    private IPEndPoint? peer;
    private string client = Nonce(), session = "";
    private long epoch, lastReceived, outgoing, lastHeard, guestGeneration;
    private static string Nonce() => Guid.NewGuid().ToString("N");

    internal DiamondLink(bool host, string ipv4, int port, string token) : this(host, ipv4, port, token, null) {}
    internal DiamondLink(bool host, string ipv4, int port, string token, DoorTarget? target)
    {
        if (!IPAddress.TryParse(ipv4, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.Broadcast) || ip.GetAddressBytes()[0] >= 224 ||
            port is < 1 or > 65535 || !UdpWire.ValidToken(token))
            throw new ArgumentException("Expected a unicast IPv4, UDP port 1..65535, and a 32-digit hexadecimal session token.");
        this.host = host;
        this.token = token;
        if (target != null) Door = new DoorChannel(host, target, clock);
        address = new IPEndPoint(ip, port);
        socket = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            if (host) socket.Client.Bind(address);
            else socket.Connect(address); // OS filters incoming traffic to this host/port.
            socket.Client.ReceiveTimeout = 30;
            worker = new Thread(Run) { IsBackground = true, Name = "Hero co-op UDP" };
            worker.Start();
        }
        catch { socket.Dispose(); throw; }
    }

    internal void Publish(int map, int x, int y, int z)
    {
        var position = new GridPosition(map, x, y, z);
        SetPosition(position.Valid ? position : null);
    }
    internal void ClearLocal() => SetPosition(null);

    private void SetPosition(GridPosition? position)
    {
        long now = clock.ElapsedMilliseconds;
        bool changed = position?.Map != published.Position?.Map ||
            (position.HasValue && now - published.Timestamp >= TimeoutMs);
        published = new Sample(position, published.Generation + (changed ? 1 : 0), now);
        Door?.Position(published.Position, published.Generation, now);
        outbound.Put(published);
    }

    internal bool TryGetRemote(int localMap, out GridPosition remote)
    {
        inbound.Drain(ref displayed);
        long now = clock.ElapsedMilliseconds;
        if (!stopped && fault == null && published.Position?.Map == localMap &&
            now - published.Timestamp < TimeoutMs && displayed.Generation == published.Generation &&
            now - displayed.Timestamp < TimeoutMs && displayed.Position is GridPosition grid && grid.Map == localMap)
        {
            remote = grid;
            return true;
        }
        remote = default;
        return false;
    }

    private void Run()
    {
        try
        {
            long nextSend = 0;
            while (!stopped)
            {
                long now = clock.ElapsedMilliseconds;
                outbound.Drain(ref local);
                if (now - local.Timestamp >= TimeoutMs) local = local with { Position = null };
                if (session.Length != 0 && now - lastHeard >= TimeoutMs) Disconnect(now);
                if (!host && now >= nextSend)
                {
                    if (session.Length == 0) Send(Hello, 0, 0, 0, null);
                    else Send(Report, ++outgoing, epoch, local.Generation, local.Position);
                    nextSend = now + SendIntervalMs;
                }
                if (!UdpWire.Receive(socket, out Packet packet, out var sender, Shape) ||
                    packet.Version != 2 || packet.Token != token || packet.Actor != (host ? 1 : 0) ||
                    !Guid.TryParseExact(packet.Client, "N", out _) || packet.Position is { Valid: false }) continue;
                if (host) ReceiveGuest(packet, sender, now);
                else ReceiveHost(packet, now);
            }
        }
        catch (Exception error)
        {
            if (!stopped) fault = error.GetType().Name + ": " + error.Message;
        }
        finally { inbound.Put(default); Door?.Lost(); }
    }

    private static bool Shape(JsonElement root)
    {
        // Deserialization alone defaults absent numeric fields to zero, which
        // could turn a truncated observation into a valid origin/host actor.
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Actor", out _) ||
            !root.TryGetProperty("Sequence", out _) || !root.TryGetProperty("Epoch", out _) ||
            !root.TryGetProperty("LocalEpoch", out _) || !root.TryGetProperty("Position", out var pos)) return false;
        if (root.TryGetProperty("D",out var door) && !DoorFrame.Shape(door)) return false;
        return pos.ValueKind == JsonValueKind.Null || (pos.ValueKind == JsonValueKind.Object &&
            pos.TryGetProperty("X", out _) && pos.TryGetProperty("Y", out _) && pos.TryGetProperty("Z", out _));
    }

    private void ReceiveGuest(Packet p, IPEndPoint sender, long now)
    {
        if (peer != null && (!peer.Equals(sender) || p.Client != client)) return;
        if (p.Kind == Hello && p.Session == "" && p.Sequence == 0 && p.Epoch == 0 && p.LocalEpoch == 0 && p.Position == null)
        {
            if (peer == null)
            {
                peer = sender;
                client = p.Client;
                session = Nonce();
                doorNegotiated = Door != null && p.Cap == Door.Target.Capability;
                lastHeard = now;
            }
            if (lastReceived == 0) Send(Welcome, 0, local.Generation, 0, null);
            return;
        }
        if (peer == null || p.Kind != Report || p.Session != session || p.Sequence <= lastReceived ||
            p.LocalEpoch < 1 || p.LocalEpoch < guestGeneration || p.Epoch < 1 || p.Epoch > local.Generation) return;
        // During travel, advertise the new epoch without applying old input.
        if (!UdpWire.AcceptsInput(p.Epoch, local.Generation, p.Sequence, lastReceived))
        {
            Send(Snapshot, ++outgoing, local.Generation, 0, null);
            return;
        }
        lastReceived = p.Sequence;
        lastHeard = now;
        guestGeneration = p.LocalEpoch;
        var sameMap = local.Position.HasValue && local.Position.Value.Map == p.Position?.Map;
        inbound.Put(new Sample(sameMap ? p.Position : null, local.Generation, now));
        if (doorNegotiated) Door!.Receive(session,local.Generation,guestGeneration,local.Generation,sameMap?p.Position:null,p.D,now);
        Send(Snapshot, ++outgoing, local.Generation, guestGeneration, sameMap ? local.Position : null);
    }

    private void ReceiveHost(Packet p, long now)
    {
        if (p.Client != client || !Guid.TryParseExact(p.Session, "N", out _) || p.Epoch < 1) return;
        if (session.Length == 0)
        {
            if (p.Kind != Welcome || p.Sequence != 0 || p.Position != null || p.LocalEpoch != 0) return;
            session = p.Session;
            doorNegotiated = Door != null && p.Cap == Door.Target.Capability;
            epoch = p.Epoch;
            lastHeard = now;
            return;
        }
        if (p.Kind != Snapshot || p.Session != session || p.LocalEpoch < 0 ||
            p.LocalEpoch > local.Generation || !UdpWire.AcceptsSnapshot(p.Epoch, epoch, p.Sequence, lastReceived)) return;
        lastReceived = p.Sequence;
        lastHeard = now;
        epoch = p.Epoch;
        inbound.Put(new Sample(p.Position, p.LocalEpoch, now));
        if (doorNegotiated) Door!.Receive(session,epoch,p.LocalEpoch,local.Generation,
            p.LocalEpoch==local.Generation ? p.Position : null,p.D,now);
    }

    private void Send(int kind, long sequence, long hostEpoch, long localEpoch, GridPosition? position)
    {
        var cap = kind == Hello || kind == Welcome && doorNegotiated ? Door?.Target.Capability : null;
        var payload = doorNegotiated && kind is Report or Snapshot ? Door!.ToSend(session,hostEpoch,localEpoch) : null;
        var bytes = UdpWire.Encode(new Packet(2, token, kind, client, session, host ? 0 : 1,
            sequence, hostEpoch, localEpoch, position,cap,payload));
        if (bytes.Length > 512) throw new InvalidOperationException("UDP frame exceeds the v2 limit.");
        try
        {
            if (host) socket.Send(bytes, bytes.Length, peer!);
            else socket.Send(bytes, bytes.Length);
        }
        catch (SocketException error) when (UdpWire.Transient(error.SocketErrorCode))
        {
            // Leave the lease clock running. The heartbeat retries when the VPN returns.
        }
    }

    private void Disconnect(long now)
    {
        peer = null;
        doorNegotiated = false;
        Door?.Lost();
        client = Nonce();
        session = "";
        epoch = lastReceived = outgoing = guestGeneration = 0;
        inbound.Put(new Sample(null, local.Generation, now));
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        socket.Dispose();
        worker.Join();
    }
}
