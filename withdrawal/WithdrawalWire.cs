using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HerosAdventureCoop.Net;

namespace HerosAdventureCoop.Net
{
    internal sealed class CoopNetworkRawConfig
    {
        [JsonPropertyName("allowNonLoopback")]
        public bool AllowNonLoopback { get; set; }

        [JsonPropertyName("bindAddress")]
        public string BindAddress { get; set; }

        [JsonPropertyName("hostAddress")]
        public string HostAddress { get; set; }

        [JsonPropertyName("sharedSecret")]
        public string SharedSecret { get; set; }

        [JsonPropertyName("basePort")]
        public int? BasePort { get; set; }
    }

    internal sealed record CoopNetworkSettings(
        bool AllowNonLoopback,
        bool IsGameHost,
        string BindAddress,
        string HostAddress,
        int BasePort,
        string EffectiveToken,
        string SharedSecret)
    {
        internal string ModeLabel => AllowNonLoopback ? "LanVpn" : "Loopback";
    }

    internal static class CoopNetworkRuntime
    {
        internal static CoopNetworkSettings Active { get; set; }
        internal static bool HasValidatedSession => Active != null;
    }

    // Pure C# fail-closed LAN / Radmin VPN (26.0.0.0/8) / Tailscale (100.64.0.0/10) network policy (v42).
    internal static class CoopNetworkPolicy
    {
        internal const int MinSharedSecretChars = 16;

        internal static int CountNonWhitespace(string value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            int n = 0;
            for (int i = 0; i < value.Length; i++)
                if (!char.IsWhiteSpace(value[i])) n++;
            return n;
        }

        internal static bool IsValidSharedSecret(string secret) =>
            CountNonWhitespace(secret) >= MinSharedSecretChars;

        // Allowed IPv4 ranges:
        // - 0.0.0.0 (ONLY when allowAnyForBind == true)
        // - Loopback: 127.0.0.0/8
        // - RFC1918 LAN: 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16
        // - Tailscale CGNAT: 100.64.0.0/10
        // - Radmin VPN: 26.0.0.0/8
        // Public internet IPs, link-local 169.254/16, multicast, and broadcast are rejected fail-closed.
        internal static bool IsAllowedPrivateOrVpnIpv4(IPAddress ip, bool allowAnyForBind)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            if (ip.Equals(IPAddress.Broadcast)) return false;
            if (ip.Equals(IPAddress.Any)) return allowAnyForBind;

            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4 || b[0] >= 224) return false;
            if (b[0] == 127) return true;                                  // Loopback 127.0.0.0/8
            if (b[0] == 10) return true;                                   // RFC1918 10.0.0.0/8
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;      // RFC1918 172.16.0.0/12
            if (b[0] == 192 && b[1] == 168) return true;                   // RFC1918 192.168.0.0/16
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;     // Tailscale 100.64.0.0/10
            if (b[0] == 26) return true;                                   // Radmin VPN 26.0.0.0/8
            return false;
        }

        internal static bool IsAllowedPrivateOrVpnIpv4String(string ipv4, bool allowAnyForBind, out IPAddress parsed)
        {
            parsed = null;
            if (string.IsNullOrWhiteSpace(ipv4)) return false;
            if (!IPAddress.TryParse(ipv4.Trim(), out var ip)) return false;
            if (!IsAllowedPrivateOrVpnIpv4(ip, allowAnyForBind)) return false;
            parsed = ip;
            return true;
        }

        internal static string DeriveSessionToken(string baseToken, string sharedSecret)
        {
            byte[] keyBytes = Encoding.UTF8.GetBytes((sharedSecret ?? "").Trim());
            byte[] msgBytes = Encoding.ASCII.GetBytes("Hero/coop-lan-vpn/v42/" + (baseToken ?? "").Trim().ToUpperInvariant());
            byte[] digest = HMACSHA256.HashData(keyBytes, msgBytes);
            return Convert.ToHexString(digest.AsSpan(0, 16));
        }

        internal static CoopNetworkSettings Validate(
            CoopNetworkRawConfig raw,
            bool isHost,
            int fallbackBasePort,
            string fallbackToken,
            out string warning)
        {
            warning = null;
            int safeFallbackPort = (fallbackBasePort >= 1 && fallbackBasePort <= 65525) ? fallbackBasePort : 32181;
            string safeToken = UdpWire.ValidToken(fallbackToken) ? fallbackToken : "00112233445566778899AABBCCDDEEFF";

            if (raw == null || !raw.AllowNonLoopback)
                return new CoopNetworkSettings(false, isHost, "127.0.0.1", "127.0.0.1", safeFallbackPort, safeToken, "");

            string secret = (raw.SharedSecret ?? "").Trim();
            if (!IsValidSharedSecret(secret))
            {
                warning = "reason=missing-shared-secret (require >=16 non-whitespace chars); falling back to Loopback";
                return new CoopNetworkSettings(false, isHost, "127.0.0.1", "127.0.0.1", safeFallbackPort, safeToken, "");
            }

            string rawBind = string.IsNullOrWhiteSpace(raw.BindAddress) ? "0.0.0.0" : raw.BindAddress.Trim();
            if (!IsAllowedPrivateOrVpnIpv4String(rawBind, allowAnyForBind: true, out var bindIp))
            {
                warning = "reason=disallowed-bind-address:" + rawBind + "; falling back to Loopback";
                return new CoopNetworkSettings(false, isHost, "127.0.0.1", "127.0.0.1", safeFallbackPort, safeToken, "");
            }

            string rawHost = string.IsNullOrWhiteSpace(raw.HostAddress)
                ? (isHost ? (bindIp.Equals(IPAddress.Any) ? "127.0.0.1" : bindIp.ToString()) : "")
                : raw.HostAddress.Trim();
            if (isHost && rawHost == "0.0.0.0") rawHost = "127.0.0.1";

            if (!IsAllowedPrivateOrVpnIpv4String(rawHost, allowAnyForBind: false, out var hostIp))
            {
                warning = "reason=disallowed-host-address:" + (string.IsNullOrEmpty(rawHost) ? "<empty>" : rawHost) + "; falling back to Loopback";
                return new CoopNetworkSettings(false, isHost, "127.0.0.1", "127.0.0.1", safeFallbackPort, safeToken, "");
            }

            int port = raw.BasePort ?? safeFallbackPort;
            if (port < 1024 || port > 65525)
            {
                warning = "reason=invalid-base-port:" + port + "; falling back to Loopback";
                return new CoopNetworkSettings(false, isHost, "127.0.0.1", "127.0.0.1", safeFallbackPort, safeToken, "");
            }

            string derivedToken = DeriveSessionToken(safeToken, secret);
            return new CoopNetworkSettings(true, isHost, bindIp.ToString(), hostIp.ToString(), port, derivedToken, secret);
        }

        internal static string ResolveConfigPath(string bepInExRootPath)
        {
            if (string.IsNullOrWhiteSpace(bepInExRootPath)) return null;
            string[] candidates =
            {
                Path.Combine(bepInExRootPath, "config", "HerosAdventureCoop.network.json"),
                Path.Combine(bepInExRootPath, "config", "coop-network.json"),
                Path.Combine(bepInExRootPath, "plugins", "HerosAdventureCoop.network.json")
            };
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i])) return candidates[i];
            return null;
        }

        internal static CoopNetworkSettings LoadFromBepInExRoot(
            string bepInExRootPath,
            bool isHost,
            int fallbackBasePort,
            string fallbackToken,
            out string loadedPath,
            out string warning)
        {
            loadedPath = ResolveConfigPath(bepInExRootPath);
            if (loadedPath == null)
            {
                warning = null;
                return Validate(null, isHost, fallbackBasePort, fallbackToken, out _);
            }
            try
            {
                string json = File.ReadAllText(loadedPath, Encoding.UTF8);
                var opts = new JsonSerializerOptions
                {
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                    PropertyNameCaseInsensitive = true
                };
                var raw = JsonSerializer.Deserialize<CoopNetworkRawConfig>(json, opts);
                return Validate(raw, isHost, fallbackBasePort, fallbackToken, out warning);
            }
            catch (Exception e)
            {
                warning = "reason=invalid-network-json:" + e.GetBaseException().Message + "; falling back to Loopback";
                return Validate(null, isHost, fallbackBasePort, fallbackToken, out _);
            }
        }
    }
}

namespace HerosAdventureCoop.Stash
{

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
    private const int Header = 96, Tag = 32, MaxPayload = 2048, RetryMs = 350, DefaultLeaseMs = 5000, LanLeaseMs = 8000;
    private readonly bool host;
    private readonly bool listen;
    private readonly bool allowNonLoopback;
    private readonly int leaseMs;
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

    internal WithdrawalWire(
        bool host,
        string ipv4,
        int port,
        string token,
        Guid campaign,
        bool allowNonLoopback = false,
        string bindIpv4 = null,
        bool? listenOverride = null,
        string sharedSecret = null)
    {
        if (port is < 1 or > 65535 || !UdpWire.ValidToken(token) || campaign == Guid.Empty)
            throw new ArgumentException("Invalid withdrawal pairing parameters");

        this.host = host;
        this.allowNonLoopback = allowNonLoopback;
        this.listen = listenOverride ?? host;
        this.leaseMs = allowNonLoopback ? LanLeaseMs : DefaultLeaseMs;
        this.campaign = campaign;

        IPAddress targetIp;
        IPAddress bindIp;
        if (!allowNonLoopback)
        {
            if (!IPAddress.TryParse(ipv4, out targetIp) || !targetIp.Equals(IPAddress.Loopback))
                throw new ArgumentException("Invalid offline withdrawal pairing");
            bindIp = targetIp;
        }
        else
        {
            if (!CoopNetworkPolicy.IsValidSharedSecret(sharedSecret))
                throw new ArgumentException("Non-loopback WithdrawalWire requires sharedSecret >= 16 chars");
            string rawBind = string.IsNullOrWhiteSpace(bindIpv4) ? (this.listen ? "0.0.0.0" : "0.0.0.0") : bindIpv4;
            if (!CoopNetworkPolicy.IsAllowedPrivateOrVpnIpv4String(rawBind, allowAnyForBind: true, out bindIp))
                throw new ArgumentException("Disallowed bind IPv4 for WithdrawalWire");
            if (!this.listen)
            {
                if (!CoopNetworkPolicy.IsAllowedPrivateOrVpnIpv4String(ipv4, allowAnyForBind: false, out targetIp))
                    throw new ArgumentException("Disallowed target host IPv4 for WithdrawalWire");
            }
            else
            {
                targetIp = bindIp;
            }
        }

        address = new IPEndPoint(targetIp, port);
        using var mac = new HMACSHA256(Convert.FromHexString(token));
        string domain = allowNonLoopback
            ? "Hero/withdrawal/0.9.6/" + campaign.ToString("N") + "/lan/" + sharedSecret.Trim()
            : "Hero/withdrawal/0.9.6/" + campaign.ToString("N");
        key = mac.ComputeHash(Encoding.ASCII.GetBytes(domain));
        socket = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            socket.ExclusiveAddressUse = true;
            if (this.listen)
            {
                socket.Client.Bind(new IPEndPoint(bindIp, port));
            }
            else
            {
                socket.Client.Bind(new IPEndPoint(bindIp, 0));
                socket.Connect(address);
            }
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
        if (activeStashSession != session || heard != 0 && now - heard >= leaseMs)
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
            if (now >= next && (!listen || peer != null)) Send(now);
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
        if (listen) socket.Send(packet, packet.Length, peer);
        else socket.Send(packet, packet.Length);
        next = now + RetryMs;
    }

    private bool Accept(byte[] packet, IPEndPoint sender, long now)
    {
        bool validSenderIp = allowNonLoopback
            ? CoopNetworkPolicy.IsAllowedPrivateOrVpnIpv4(sender.Address, allowAnyForBind: false)
            : IPAddress.Loopback.Equals(sender.Address);
        if (packet.Length < Header+Tag || packet.Length > Header+MaxPayload+Tag ||
            !validSenderIp ||
            (listen ? peer != null && !peer.Equals(sender) : !address.Equals(sender))) return false;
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

        // v42 reverse-channel dial-in punch: when Join is Channel Authority (host==true, listen==false) dialing
        // Host's UDP listener (host==false, listen==true), Join's initial HMAC-valid Welcome has client==Guid.Empty
        // and introduces Join's sender endpoint so Host can immediately reply with Hello(clientNonce).
        if (!host && listen && peer == null && verb == WithdrawalVerb.Welcome &&
            client == Guid.Empty && authority != Guid.Empty && seq > received && n == 0 && receipt == Guid.Empty)
        {
            peer = sender;
            received = seq;
            heard = now;
            next = 0;
            return true;
        }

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
            next = 0;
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
}
