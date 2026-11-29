#nullable enable
using System;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace HerosAdventureCoop.Net;

internal readonly record struct GridPosition(
    int Map,
    int X,
    int Y,
    int Z,
    int? Wx = null,
    int? Wy = null,
    int? Wz = null,
    byte? Moving = null)
{
    internal bool Valid => Map > 0 && X is >= short.MinValue and <= short.MaxValue &&
        Y is >= short.MinValue and <= short.MaxValue && Z is >= short.MinValue and <= short.MaxValue &&
        (!Wx.HasValue || Wx.Value is >= -10_000_000 and <= 10_000_000) &&
        (!Wy.HasValue || Wy.Value is >= -10_000_000 and <= 10_000_000) &&
        (!Wz.HasValue || Wz.Value is >= -10_000_000 and <= 10_000_000) &&
        (!Moving.HasValue || Moving.Value <= 2);
    internal bool HasWorld => Wx.HasValue && Wy.HasValue;
    internal bool IsMoving => Moving.HasValue && Moving.Value != 0;
    internal byte Locomotion => Moving.HasValue && Moving.Value <= 2 ? Moving.Value : (byte)0;
}

// V1's four scripted steps describe the fixture courtyard, not the game's grid.
// V2 carries a committed position, preserves the V1 UDP/JSON limits and uses
// the same host epoch and monotonic input/snapshot acceptance rules.
internal readonly record struct Packet(int Version, string Token, int Kind, string Client,
    string Session, int Actor, long Sequence, long Epoch, long LocalEpoch, GridPosition? Position, string? Auth = null);

internal sealed class DiamondLink : IDisposable
{
    private const int Hello = 1, Welcome = 2, Report = 3, Snapshot = 4;
    private const int DefaultTimeoutMs = 3000, LanTimeoutMs = 5000, ActiveSendIntervalMs = 35, IdleSendIntervalMs = 140, ActiveHoldMs = 450, MinChangeSendMs = 30;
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

    private readonly Latest outbound = new(), inbound = new(), inboundAnyMap = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Thread worker;
    private readonly UdpClient socket;
    private readonly bool host;
    private readonly bool allowNonLoopback;
    private readonly int timeoutMs;
    private readonly string token;
    private readonly byte[]? macKey;
    private readonly IPEndPoint address;
    private volatile bool stopped;
    private volatile string? fault;
    internal string? Fault => fault;

    // Main-thread state. Generation changes even when A -> B -> A is coalesced
    // to a single outbound datagram.
    private Sample published = new(null, 1, 0), displayed, displayedAnyMap;

    // The following fields belong exclusively to the socket worker.
    private Sample local = new(null, 1, 0);
    private IPEndPoint? peer;
    private string client = Nonce(), session = "";
    private long epoch, lastReceived, outgoing, lastHeard, guestGeneration;
    private int? lastGuestMap;
    private static string Nonce() => Guid.NewGuid().ToString("N");

    internal DiamondLink(
        bool host,
        string ipv4,
        int port,
        string token,
        bool allowNonLoopback = false,
        string? bindIpv4 = null,
        string? sharedSecret = null)
    {
        if (port is < 1 or > 65535 || !UdpWire.ValidToken(token))
            throw new ArgumentException("Expected UDP port 1..65535 and a 32-digit hexadecimal session token.");

        this.host = host;
        this.allowNonLoopback = allowNonLoopback;
        this.timeoutMs = allowNonLoopback ? LanTimeoutMs : DefaultTimeoutMs;
        this.token = token;

        IPAddress targetIp;
        IPAddress bindIp;
        if (!allowNonLoopback)
        {
            if (!IPAddress.TryParse(ipv4, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork ||
                parsed.Equals(IPAddress.Any) || parsed.Equals(IPAddress.Broadcast) || parsed.GetAddressBytes()[0] >= 224)
                throw new ArgumentException("Expected a unicast IPv4, UDP port 1..65535, and a 32-digit hexadecimal session token.");
            targetIp = parsed;
            bindIp = parsed;
            macKey = null;
        }
        else
        {
            if (!CoopNetworkPolicy.IsValidSharedSecret(sharedSecret))
                throw new ArgumentException("Non-loopback DiamondLink requires sharedSecret >= 16 chars.");
            string rawBind = string.IsNullOrWhiteSpace(bindIpv4) ? "0.0.0.0" : bindIpv4!;
            if (!CoopNetworkPolicy.IsAllowedPrivateOrVpnIpv4String(rawBind, allowAnyForBind: true, out var bIp))
                throw new ArgumentException("Disallowed bind IPv4 for DiamondLink.");
            bindIp = bIp;
            if (!host)
            {
                if (!CoopNetworkPolicy.IsAllowedPrivateOrVpnIpv4String(ipv4, allowAnyForBind: false, out var tIp))
                    throw new ArgumentException("Disallowed target host IPv4 for DiamondLink.");
                targetIp = tIp;
            }
            else
            {
                targetIp = bindIp;
            }
            macKey = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(sharedSecret!.Trim()),
                Encoding.ASCII.GetBytes("Hero/diamond-link/v42/" + token.ToUpperInvariant()));
        }

        address = new IPEndPoint(targetIp, port);
        socket = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            if (host)
            {
                socket.Client.Bind(new IPEndPoint(bindIp, port));
            }
            else
            {
                if (!bindIp.Equals(IPAddress.Any))
                    socket.Client.Bind(new IPEndPoint(bindIp, 0));
                socket.Connect(address); // OS filters incoming traffic to this host/port.
            }
            socket.Client.ReceiveTimeout = 20;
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
    internal void Publish(int map, int x, int y, int z, float worldX, float worldY, float worldZ, bool moving) =>
        Publish(map, x, y, z, worldX, worldY, worldZ, moving ? (byte)1 : (byte)0);

    internal void Publish(int map, int x, int y, int z, float worldX, float worldY, float worldZ, byte locomotion)
    {
        int wx = (int)Math.Clamp(Math.Round(worldX * 100f, MidpointRounding.AwayFromZero), -10_000_000, 10_000_000);
        int wy = (int)Math.Clamp(Math.Round(worldY * 100f, MidpointRounding.AwayFromZero), -10_000_000, 10_000_000);
        int wz = (int)Math.Clamp(Math.Round(worldZ * 100f, MidpointRounding.AwayFromZero), -10_000_000, 10_000_000);
        byte mode = locomotion <= 2 ? locomotion : (byte)0;
        var position = new GridPosition(map, x, y, z, wx, wy, wz, mode);
        SetPosition(position.Valid ? position : null);
    }
    internal void ClearLocal() => SetPosition(null);

    private void SetPosition(GridPosition? position)
    {
        long now = clock.ElapsedMilliseconds;
        bool mapChanged = position?.Map != published.Position?.Map;
        bool changed = mapChanged || (position.HasValue && now - published.Timestamp >= timeoutMs);
        published = new Sample(position, published.Generation + (changed ? 1 : 0), now);
        if (mapChanged)
        {
            displayed = default;
            inbound.Put(default);
        }
        outbound.Put(published);
    }

    internal bool TryGetRemote(int localMap, out GridPosition remote)
    {
        inbound.Drain(ref displayed);
        long now = clock.ElapsedMilliseconds;
        if (!stopped && fault == null && published.Position?.Map == localMap &&
            now - published.Timestamp < timeoutMs && displayed.Generation == published.Generation &&
            now - displayed.Timestamp < timeoutMs && displayed.Position is GridPosition grid && grid.Map == localMap)
        {
            remote = grid;
            return true;
        }
        remote = default;
        return false;
    }

    // v40: Returns the peer's latest fresh roaming position regardless of map,
    // powering strict same-map battle gating and World Map partner markers.
    internal bool TryGetRemoteAnyMap(out GridPosition remote)
    {
        inboundAnyMap.Drain(ref displayedAnyMap);
        long now = clock.ElapsedMilliseconds;
        if (!stopped && fault == null &&
            now - displayedAnyMap.Timestamp < timeoutMs &&
            displayedAnyMap.Position is GridPosition grid && grid.Valid)
        {
            remote = grid;
            return true;
        }
        remote = default;
        return false;
    }

    private static bool PositionChangedSignificantly(GridPosition? a, GridPosition? b)
    {
        if (a.HasValue != b.HasValue) return true;
        if (!a.HasValue) return false;
        var p = a.Value;
        var q = b!.Value;
        if (p.Map != q.Map || p.X != q.X || p.Y != q.Y || p.Z != q.Z || p.Moving != q.Moving) return true;
        if (p.Wx.HasValue != q.Wx.HasValue || p.Wy.HasValue != q.Wy.HasValue) return true;
        if (p.Wx.HasValue && (Math.Abs(p.Wx.Value - q.Wx!.Value) >= 3 || Math.Abs(p.Wy!.Value - q.Wy!.Value) >= 3)) return true;
        return false;
    }

    private void Run()
    {
        try
        {
            long nextSend = 0, lastSentAt = 0, activeUntil = 0;
            GridPosition? lastSentPosition = null;
            while (!stopped)
            {
                long now = clock.ElapsedMilliseconds;
                outbound.Drain(ref local);
                if (now - local.Timestamp >= timeoutMs) local = local with { Position = null };
                if (session.Length != 0 && now - lastHeard >= timeoutMs) Disconnect(now);
                if (!host)
                {
                    bool posChanged = PositionChangedSignificantly(local.Position, lastSentPosition);
                    if (posChanged && local.Position.HasValue) activeUntil = now + ActiveHoldMs;
                    bool sendNow = now >= nextSend || (session.Length != 0 && posChanged && now - lastSentAt >= MinChangeSendMs);
                    if (sendNow)
                    {
                        if (session.Length == 0) Send(Hello, 0, 0, 0, null);
                        else Send(Report, ++outgoing, epoch, local.Generation, local.Position);
                        lastSentPosition = local.Position;
                        lastSentAt = now;
                        int interval = (session.Length != 0 && now < activeUntil) ? ActiveSendIntervalMs : IdleSendIntervalMs;
                        nextSend = now + interval;
                    }
                }
                else if (peer != null && session.Length != 0 && guestGeneration > 0)
                {
                    // v35+v38: Proactively push Host movement AND map-change/clear transitions immediately
                    // so Guest hides Host's avatar in <40ms instead of keeping a frozen clone on the old map.
                    bool hostMoved = PositionChangedSignificantly(local.Position, lastSentPosition);
                    bool hostMapChanged = local.Position?.Map != lastSentPosition?.Map;
                    if (hostMapChanged || (hostMoved && now - lastSentAt >= ActiveSendIntervalMs))
                    {
                        bool sameMap = local.Position.HasValue && lastGuestMap.HasValue &&
                            local.Position.Value.Map == lastGuestMap.Value;
                        Send(Snapshot, ++outgoing, local.Generation, guestGeneration, local.Position);
                        if (!sameMap) inbound.Put(new Sample(null, local.Generation, now));
                        lastSentPosition = local.Position;
                        lastSentAt = now;
                    }
                }
                if (!UdpWire.Receive(socket, out Packet packet, out var sender, Shape) ||
                    (allowNonLoopback && !CoopNetworkPolicy.IsAllowedPrivateOrVpnIpv4(sender.Address, allowAnyForBind: false)) ||
                    packet.Version != 2 || packet.Token != token || packet.Actor != (host ? 1 : 0) ||
                    !Guid.TryParseExact(packet.Client, "N", out _) || packet.Position is { Valid: false } ||
                    !VerifyPacketAuth(packet)) continue;
                if (host) ReceiveGuest(packet, sender, now);
                else ReceiveHost(packet, now);
            }
        }
        catch (Exception error)
        {
            if (!stopped) fault = error.GetType().Name + ": " + error.Message;
        }
        finally { inbound.Put(default); }
    }

    private static bool Shape(JsonElement root)
    {
        // Deserialization alone defaults absent numeric fields to zero, which
        // could turn a truncated observation into a valid origin/host actor.
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Actor", out _) ||
            !root.TryGetProperty("Sequence", out _) || !root.TryGetProperty("Epoch", out _) ||
            !root.TryGetProperty("LocalEpoch", out _) || !root.TryGetProperty("Position", out var pos)) return false;
        return pos.ValueKind == JsonValueKind.Null || (pos.ValueKind == JsonValueKind.Object &&
            pos.TryGetProperty("X", out _) && pos.TryGetProperty("Y", out _) && pos.TryGetProperty("Z", out _));
    }

    private string? ComputePacketAuth(int kind, string pktClient, string pktSession, int actor, long seq, long ep, long localEp, GridPosition? pos)
    {
        if (macKey == null) return null;
        string canonical = pos is GridPosition g
            ? string.Create(CultureInfo.InvariantCulture, $"2|{token}|{kind}|{pktClient}|{pktSession}|{actor}|{seq}|{ep}|{localEp}|{g.Map},{g.X},{g.Y},{g.Z},{g.Wx},{g.Wy},{g.Wz},{g.Moving}")
            : string.Create(CultureInfo.InvariantCulture, $"2|{token}|{kind}|{pktClient}|{pktSession}|{actor}|{seq}|{ep}|{localEp}|null");
        byte[] hash = HMACSHA256.HashData(macKey, Encoding.ASCII.GetBytes(canonical));
        return Convert.ToHexString(hash.AsSpan(0, 12));
    }

    private bool VerifyPacketAuth(Packet p)
    {
        if (macKey == null) return true;
        if (string.IsNullOrEmpty(p.Auth) || p.Auth.Length != 24) return false;
        string? expected = ComputePacketAuth(p.Kind, p.Client, p.Session, p.Actor, p.Sequence, p.Epoch, p.LocalEpoch, p.Position);
        if (expected == null) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(p.Auth),
            Encoding.ASCII.GetBytes(expected));
    }

    private void ReceiveGuest(Packet p, IPEndPoint sender, long now)
    {
        if (peer != null)
        {
            if (p.Client != client) return;
            // On LAN/VPN with HMAC packet auth, follow authenticated NAT ephemeral port rebinds seamlessly;
            // on unauthenticated loopback, enforce exact endpoint equality.
            if (!peer.Equals(sender))
            {
                if (!allowNonLoopback || p.Session != session || p.Sequence <= lastReceived)
                    return;
                peer = sender;
            }
        }
        if (p.Kind == Hello && p.Session == "" && p.Sequence == 0 && p.Epoch == 0 && p.LocalEpoch == 0 && p.Position == null)
        {
            if (peer == null)
            {
                peer = sender;
                client = p.Client;
                session = Nonce();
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
        lastGuestMap = p.Position?.Map;
        var sameMap = local.Position.HasValue && local.Position.Value.Map == p.Position?.Map;
        inbound.Put(new Sample(sameMap ? p.Position : null, local.Generation, now));
        inboundAnyMap.Put(new Sample(p.Position, local.Generation, now));
        Send(Snapshot, ++outgoing, local.Generation, guestGeneration, local.Position);
    }

    private void ReceiveHost(Packet p, long now)
    {
        if (p.Client != client || !Guid.TryParseExact(p.Session, "N", out _) || p.Epoch < 1) return;
        if (session.Length == 0)
        {
            if (p.Kind != Welcome || p.Sequence != 0 || p.Position != null || p.LocalEpoch != 0) return;
            session = p.Session;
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
        inboundAnyMap.Put(new Sample(p.Position, p.LocalEpoch, now));
    }

    private void Send(int kind, long sequence, long hostEpoch, long localEpoch, GridPosition? position)
    {
        int actor = host ? 0 : 1;
        string? auth = ComputePacketAuth(kind, client, session, actor, sequence, hostEpoch, localEpoch, position);
        var bytes = UdpWire.Encode(new Packet(2, token, kind, client, session, actor,
            sequence, hostEpoch, localEpoch, position, auth));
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
        client = Nonce();
        session = "";
        epoch = lastReceived = outgoing = guestGeneration = 0;
        lastGuestMap = null;
        inbound.Put(new Sample(null, local.Generation, now));
        inboundAnyMap.Put(new Sample(null, local.Generation, now));
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        socket.Dispose();
        worker.Join();
        if (macKey != null) CryptographicOperations.ZeroMemory(macKey);
    }
}
