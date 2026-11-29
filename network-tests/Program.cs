using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using HerosAdventureCoop.Net;
using HerosAdventureCoop.NetworkTests;

const string ip = "127.0.0.1";
const string token = "40a768b49291440b91e3ba78d6ec63d9";
const int yard = 5006;
const int town = 1301;
int port;
using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
    port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
using var host = new DiamondLink(true, ip, port, token);
using var relay = new LoopbackRelay(port);
using var guest = new DiamondLink(false, ip, relay.Port, token);

int hostMap = yard, guestMap = yard, hostX = 13, guestX = 15;
void Sample()
{
    host.Publish(hostMap, hostX, 8, 0);
    guest.Publish(guestMap, guestX, 11, 0);
}
void Until(Func<bool> check, string failure)
{
    relay.Until(() => { Sample(); return check(); }, failure);
}
bool Sees(DiamondLink link, int map, int x, int y) =>
    link.TryGetRemote(map, out var p) && p.Map == map && p.X == x && p.Y == y && p.Z == 0;
bool Both() => Sees(host, hostMap, guestX, 11) && Sees(guest, guestMap, hostX, 8);
static void Require(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
static void Passed(string name) => Console.WriteLine("PASS " + name);

Until(Both, "peers did not exchange committed grid coordinates");
var initialReport = relay.LastToHost!;
var initialSnapshot = relay.LastToGuest!;
guestX++;
Until(Both, "host did not see guest-only movement");
hostX++;
Until(Both, "guest did not see host-only movement");
Passed("each peer tracks only the other actor when one actor moves at a time");

relay.Forward = false;
relay.ToHost(initialReport);
relay.ToGuest(initialSnapshot);
relay.During(250, () => { Sample(); Require(Both(), "stale datagram reverted a position"); });
Passed("replaying older same-session report and snapshot cannot rewind either marker");

int previousX = guestX;
guestX++;
Until(() => HasPosition(relay.LastToHost, guestX), "relay did not intercept fresh position");
var fresh = relay.LastToHost!;
void KeepPrevious()
{
    Sample();
    Require(Sees(host, yard, previousX, 11), "invalid traffic changed or cleared accepted position");
}
byte[] Edit(string field, JsonNode value)
{
    var packet = JsonNode.Parse(fresh)!.AsObject();
    packet[field] = value;
    return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(packet);
}
relay.ToHost(new byte[]{ 0xff, 0x7b });
relay.ToHost(new byte[4096]);
relay.ToHost(Edit("Token", "00000000000000000000000000000000"));
relay.ToHost(Edit("Actor", 0));
relay.ToHost(Edit("Session", Guid.NewGuid().ToString("N")));
relay.ToHost(Edit("Epoch", 0));
var incomplete = JsonNode.Parse(fresh)!.AsObject();
incomplete["Position"]!.AsObject().Remove("Y");
relay.ToHost(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(incomplete));
using (var stranger = new UdpClient(AddressFamily.InterNetwork))
    stranger.Send(fresh, fresh.Length, new IPEndPoint(IPAddress.Loopback, port));
relay.During(200, KeepPrevious);
Until(() =>
{
    relay.ToHost(fresh);
    return Sees(host, yard, guestX, 11);
}, "unmodified positive-control packet rejected");
Passed("malformed, oversized, bad token/session/actor/epoch and wrong-endpoint packets rejected");

relay.Forward = true;
guestMap = town;
Until(() => !host.TryGetRemote(yard, out _) && !guest.TryGetRemote(town, out _),
    "mismatched maps did not hide both markers");
hostMap = town;
hostX = 5;
guestX = 9;
Until(Both, "map epoch did not converge after host travel");
Passed("map mismatch hides markers; same-map positions become available in the new epoch");

// Try a valid new sequence with the OLD map epoch; a sequence-only filter would accept it.
relay.Forward = false;
previousX = guestX;
guestX++;
Until(() => HasPosition(relay.LastToHost, guestX), "fresh post-travel report missing");
fresh = relay.LastToHost!;
var oldEpoch = JsonNode.Parse(initialReport)!["Epoch"]!.GetValue<long>();
Require(JsonNode.Parse(fresh)!["Epoch"]!.GetValue<long>() > oldEpoch, "host epoch did not advance");
relay.ToHost(Edit("Epoch", oldEpoch));
relay.During(180, () => { Sample(); Require(Sees(host, town, previousX, 11), "old map epoch accepted"); });
Until(() =>
{
    relay.ToHost(fresh);
    return Sees(host, town, guestX, 11);
}, "current epoch rejected");
Passed("previous-map report refused even with a fresh sequence and current endpoint");

var oldSession = JsonNode.Parse(fresh)!["Session"]!.GetValue<string>();
Until(() => !host.TryGetRemote(town, out _) && !guest.TryGetRemote(town, out _),
    "both endpoints should expire when all packets are dropped");
Passed("silent disconnect expires both markers without disposing either endpoint");
relay.Forward = true;
guestX += 2;
hostX += 3;
Until(Both, "same running links failed to reconnect");
var newSession = JsonNode.Parse(relay.LastToHost!)!["Session"]!.GetValue<string>();
Require(newSession != oldSession, "reconnect reused previous association");
relay.Forward = false;
relay.ToHost(fresh);
relay.ToGuest(initialSnapshot);
relay.During(250, () => { Sample(); Require(Both(), "packet from disconnected session accepted"); });
Passed("new association reconnects after loss and rejects previous-session datagrams");

relay.Forward = true;
relay.Until(() =>
{
    host.Publish(town, hostX, 8, 0);
    guest.ClearLocal();
    return !host.TryGetRemote(town, out _);
}, "remote marker remained visible after guest lost its native player");
Until(Both, "same-map observation did not restore visibility");
Passed("clearing and restoring a local observation propagates to peer");

relay.Until(() =>
{
    host.Publish(town, hostX, 8, 0); // Guest transport is alive, guest game sampling is suspended.
    return !host.TryGetRemote(town, out _) && !guest.TryGetRemote(town, out _);
}, "host kept showing stale coordinates while guest game sampling was suspended");
var beforeResumeSession = JsonNode.Parse(relay.LastToHost!)!["Session"]!.GetValue<string>();
guestX++;
Until(Both, "resumed sampling did not restore guest at new position");
Require(JsonNode.Parse(relay.LastToHost!)!["Session"]!.GetValue<string>() == beforeResumeSession,
    "sample timeout unexpectedly reset a live socket association");
Passed("suspended game sampling expires both views; fresh samples recover over live association");

var beforeReentry = relay.LastToGuest!;
relay.Forward = false;
guest.ClearLocal();
guest.Publish(town, guestX, 11, 0);
Require(!guest.TryGetRemote(town, out _), "same-map re-entry reused old remote snapshot");
relay.ToGuest(beforeReentry);
relay.During(220, () =>
{
    Sample();
    Require(!guest.TryGetRemote(town, out _), "previous local epoch leaked through after re-entry");
});
relay.Forward = true;
Until(Both, "current same-map re-entry epoch failed to converge");
Passed("clear and immediate same-map republication suppress old-generation snapshots");

guest.Dispose();
relay.Until(() =>
{
    host.Publish(town, hostX, 8, 0);
    return !host.TryGetRemote(town, out _);
}, "stopped guest remained visible on host");
using var replacement = new DiamondLink(false, ip, relay.Port, token);
relay.Until(() =>
{
    host.Publish(town, hostX, 8, 0);
    replacement.Publish(town, 3, 6, 0);
    return Sees(host, town, 3, 6) && Sees(replacement, town, hostX, 8);
}, "fresh joiner could not replace disconnected guest");
Passed("shutting down guest removes marker; a new joiner can reconnect");
var beforeRestart = relay.LastToGuest!;
host.Dispose();
relay.Until(() =>
{
    replacement.Publish(town, 3, 6, 0);
    return !replacement.TryGetRemote(town, out _);
}, "guest retained departed host marker");
using var restarted = new DiamondLink(true, ip, port, token);
relay.Until(() =>
{
    restarted.Publish(town, 21, 2, 0);
    replacement.Publish(town, 3, 6, 0);
    return Sees(restarted, town, 3, 6) && Sees(replacement, town, 21, 2);
}, "guest could not join restarted host on the same port");
relay.Forward = false;
relay.ToGuest(beforeRestart);
relay.During(200, () => Require(Sees(replacement, town, 21, 2), "old host snapshot crossed host restart"));
Passed("guest hides disconnected host and recovers on same-port host restart");
Console.WriteLine("12/12 real loopback integration scenarios passed");

static bool HasPosition(byte[]? bytes, int x)
{
    if (bytes == null) return false;
    return JsonNode.Parse(bytes)?["Position"]?["X"]?.GetValue<int>() == x;
}
