using HerosAdventureCoop.Stash;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

string root = Path.GetFullPath(args.Single());
if (Directory.Exists(root)) throw new ArgumentException("New fixture directory required");
var campaign = Guid.NewGuid();
var operation = Guid.NewGuid();
var writer = Guid.NewGuid();
var reader = Guid.NewGuid();
string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
string preSlot = new('A', 64), preBag = new('B', 64), postBag = new('C', 64), postSlot = new('D', 64);
int port;
using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
    port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
StashLedger Open(bool create) => StashLedger.OpenOrCreate(root, campaign, Path.Combine(root, "profile"), token, create);
void Await(Func<bool> predicate, string check)
{
    if (!SpinWait.SpinUntil(predicate, 12000)) throw new Exception(check);
    Console.WriteLine("PASS " + check);
}
bool One(StashView view) => view.Connected && view.Snapshot?.Revision == 2 &&
    view.Snapshot.Items.SequenceEqual(new[] { new StashItem(23204, 1) });

// Only synthetic digests enter this fixture. No game or native inventory is loaded.
using var join = new StashLink(false, "127.0.0.1", port, token, campaign);
using (var ledger = Open(true))
using (var host = new StashLink(true, "127.0.0.1", port, token, campaign, ledger.Snapshot))
{
    Await(() => join.View.Connected && join.View.Snapshot.Revision == 1, "initial empty snapshot");
    if (!ledger.Begin(operation, writer, preSlot, preBag, postBag) ||
        !ledger.Removed(operation, writer, postBag) || !ledger.Saved(operation, writer, postBag, postSlot))
        throw new Exception("Synthetic evidence transition failed");
    host.Publish(ledger.Snapshot);
    if (ledger.Snapshot.Items.Count != 0) throw new Exception("Pending credit escaped");
}
Await(() => !join.View.Connected && join.View.Snapshot == null, "Join clears disconnected view");
using (var ledger = Open(false))
using (var host = new StashLink(true, "127.0.0.1", port, token, campaign, ledger.Snapshot))
{
    Await(() => join.View.Connected && join.View.Snapshot.Items.Count == 0, "restart still presents pending deposit as empty");
    if (!ledger.Commit(operation, reader, postBag, postSlot)) throw new Exception("Synthetic commit failed");
    host.Publish(ledger.Snapshot);
    Await(() => One(join.View) && One(host.View), "both live views show exactly one pill after commit");
    if (ledger.Commit(operation, reader, postBag, postSlot)) throw new Exception("Duplicate proof credited");
    host.Publish(ledger.Snapshot);
}
Await(() => !join.View.Connected, "Join expires committed session");
using (var ledger = Open(false))
using (var host = new StashLink(true, "127.0.0.1", port, token, campaign, ledger.Snapshot))
    Await(() => One(join.View) && One(host.View), "both views restore one pill after another Host restart");
