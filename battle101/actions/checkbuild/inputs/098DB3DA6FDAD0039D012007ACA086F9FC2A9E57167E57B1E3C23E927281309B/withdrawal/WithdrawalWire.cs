using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HerosAdventureCoop.Net;

namespace HerosAdventureCoop.Stash;

internal enum WithdrawalVerb : byte
{
    Hello = 1, Welcome, Confirm, Poll, Alive,
    Request = 16, Proof, Permit, Final, Hold
}

internal sealed record WithdrawalMessage(WithdrawalVerb Verb, Guid Receipt, string Payload);

// Side channel for the one-pair offline pilot. The existing stash handshake supplies the
// active session. A separate pair of process nonces negotiates write capability for it.
// Call exclusively on the main thread. Each tick is nonblocking and bounded.
internal sealed class WithdrawalWire : IDisposable
{
    private const int Header = 96, Tag = 32, MaxPayload = 1050, RetryMs = 350, LeaseMs = 5000;
    private readonly bool host;
    private readonly Guid campaign;
    private readonly byte[] key;
    private readonly UdpClient socket;
    private readonly IPEndPoint address;
    private IPEndPoint peer;
    private Guid session, clientNonce, hostNonce;
    private long sent, received, heard, next;
    private WithdrawalMessage outbound, incoming;
    internal bool Ready { get; private set; }
    internal long Rejected { get; private set; }

    internal WithdrawalWire(bool host, string ipv4, int port, string token, Guid campaign)
    {
        if (!IPAddress.TryParse(ipv4, out var ip) || !ip.Equals(IPAddress.Loopback) ||
            port is < 1 or > 65535 || !UdpWire.ValidToken(token) || campaign == Guid.Empty)
            throw new ArgumentException("Invalid offline withdrawal pairing");
        this.host = host;
        this.campaign = campaign;
        address = new IPEndPoint(ip, port);
        using var mac = new HMACSHA256(Convert.FromHexString(token));
        key = mac.ComputeHash(Encoding.ASCII.GetBytes("Hero/withdrawal/0.9.6/" + campaign.ToString("N")));
        socket = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            socket.ExclusiveAddressUse = true;
            socket.Client.Bind(host ? address : new IPEndPoint(ip, 0));
            if (!host) socket.Connect(address);
            socket.Client.Blocking = false;
        }
        catch { socket.Dispose(); throw; }
    }

    private static bool ApplicationVerb(WithdrawalVerb verb, bool fromHost) => fromHost
        ? verb is WithdrawalVerb.Permit or WithdrawalVerb.Final or WithdrawalVerb.Hold
        : verb is WithdrawalVerb.Request or WithdrawalVerb.Proof;

    internal void Set(WithdrawalVerb verb, Guid receipt, string payload)
    {
        if (!Ready || !ApplicationVerb(verb, host) || receipt == Guid.Empty || payload == null ||
            payload.Length > MaxPayload)
            throw new InvalidOperationException("Invalid withdrawal publication or inactive write session");
        foreach (char c in payload)
            if (c < ' ' || c > '~') throw new ArgumentException("Non-ASCII withdrawal evidence");
        if (outbound?.Verb == verb && outbound.Receipt == receipt && outbound.Payload == payload) return;
        outbound = new WithdrawalMessage(verb, receipt, payload);
        next = 0;
    }

    internal void Clear() { outbound = null; }
    internal bool TryRead(out WithdrawalMessage message)
    {
        message = incoming;
        incoming = null;
        return Ready && message != null;
    }

    private void Reset(Guid active)
    {
        session = active;
        clientNonce = host ? Guid.Empty : Guid.NewGuid();
        hostNonce = host ? Guid.NewGuid() : Guid.Empty;
        Ready = false;
        peer = null;
        incoming = outbound = null;
        received = sent = heard = next = 0;
    }

    internal void Tick(Guid activeStashSession)
    {
        long now = Environment.TickCount64;
        if (activeStashSession != session || heard != 0 && now - heard >= LeaseMs)
            Reset(activeStashSession);
        if (session == Guid.Empty) return;
        try
        {
            for (int i = 0; i < 16 && socket.Client.Poll(0, SelectMode.SelectRead); i++)
            {
                var sender = new IPEndPoint(IPAddress.Any, 0);
                byte[] packet = socket.Receive(ref sender);
                if (!Accept(packet, sender, now)) Rejected++;
            }
            if (now >= next && (!host || peer != null)) Send(now);
        }
        catch (SocketException ex) when (UdpWire.Transient(ex.SocketErrorCode)) { }
    }

    private void Send(long now)
    {
        WithdrawalVerb verb = host
            ? Ready ? WithdrawalVerb.Alive : WithdrawalVerb.Welcome
            : hostNonce == Guid.Empty ? WithdrawalVerb.Hello : Ready ? WithdrawalVerb.Poll : WithdrawalVerb.Confirm;
        var msg = Ready ? outbound : null;
        if (msg != null) verb = msg.Verb;
        int n = msg?.Payload.Length ?? 0;
        var packet = new byte[Header + n + Tag];
        var b = packet.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(b, 0x48415744); // HAWD
        b[4] = 96;
        b[5] = (byte)verb;
        BinaryPrimitives.WriteUInt16BigEndian(b.Slice(6), (ushort)n);
        campaign.TryWriteBytes(b.Slice(8, 16));
        session.TryWriteBytes(b.Slice(24, 16));
        clientNonce.TryWriteBytes(b.Slice(40, 16));
        hostNonce.TryWriteBytes(b.Slice(56, 16));
        BinaryPrimitives.WriteInt64BigEndian(b.Slice(72), checked(++sent));
        (msg?.Receipt ?? Guid.Empty).TryWriteBytes(b.Slice(80, 16));
        if (n != 0) Encoding.ASCII.GetBytes(msg.Payload, 0, n, packet, Header);
        using var mac = new HMACSHA256(key);
        mac.ComputeHash(packet, 0, Header+n).CopyTo(packet, Header+n);
        if (host) socket.Send(packet, packet.Length, peer);
        else socket.Send(packet, packet.Length);
        next = now + RetryMs;
    }

    private bool Accept(byte[] packet, IPEndPoint sender, long now)
    {
        if (packet.Length < Header+Tag || packet.Length > Header+MaxPayload+Tag ||
            !IPAddress.Loopback.Equals(sender.Address) ||
            (host ? peer != null && !peer.Equals(sender) : !address.Equals(sender))) return false;
        var b = packet.AsSpan();
        int n = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(6));
        if (BinaryPrimitives.ReadUInt32BigEndian(b) != 0x48415744 || b[4] != 96 ||
            packet.Length != Header+n+Tag || new Guid(b.Slice(8, 16)) != campaign ||
            new Guid(b.Slice(24, 16)) != session) return false;
        using var mac = new HMACSHA256(key);
        if (!CryptographicOperations.FixedTimeEquals(mac.ComputeHash(packet, 0, Header+n), b.Slice(Header+n))) return false;
        var verb = (WithdrawalVerb)b[5];
        var client = new Guid(b.Slice(40, 16));
        var authority = new Guid(b.Slice(56, 16));
        long seq = BinaryPrimitives.ReadInt64BigEndian(b.Slice(72));
        var receipt = new Guid(b.Slice(80, 16));
        bool app = ApplicationVerb(verb, !host);
        if (seq <= received || client == Guid.Empty || clientNonce != Guid.Empty && clientNonce != client ||
            (app ? receipt == Guid.Empty : receipt != Guid.Empty || n != 0)) return false;
        if (app)
        {
            foreach (byte c in b.Slice(Header, n)) if (c < 32 || c > 126) return false;
        }

        if (host && verb == WithdrawalVerb.Hello)
        {
            if (Ready || authority != Guid.Empty) return false;
            clientNonce = client;
            peer = sender;
        }
        else if (!host && verb == WithdrawalVerb.Welcome)
        {
            if (Ready || authority == Guid.Empty || hostNonce != Guid.Empty && hostNonce != authority) return false;
            hostNonce = authority;
        }
        else
        {
            if (clientNonce == Guid.Empty || hostNonce == Guid.Empty || authority != hostNonce) return false;
            if (host)
            {
                if (peer == null || (verb != WithdrawalVerb.Confirm && !(Ready && (verb == WithdrawalVerb.Poll || app))))
                    return false;
            }
            else if (verb != WithdrawalVerb.Alive && !app) return false;
            Ready = true;
            if (app) incoming = new WithdrawalMessage(verb, receipt, Encoding.ASCII.GetString(packet, Header, n));
        }
        received = seq;
        heard = now;
        return true;
    }

    public void Dispose()
    {
        socket.Dispose();
        CryptographicOperations.ZeroMemory(key);
        Reset(Guid.Empty);
    }
}
