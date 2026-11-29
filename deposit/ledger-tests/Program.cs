using System.Security.Cryptography;
using HerosAdventureCoop.Stash;

if (args.Length > 0 && args[0] == "--crash-child")
{
    CrashBoundaries.Child(args);
    return;
}
string root = Path.GetFullPath(args.Single());
if (Directory.Exists(root)) throw new ArgumentException("Fresh synthetic fixture required");
string profile = Path.Combine(root, "TestHost");
var campaign = Guid.NewGuid();
var origin = Guid.NewGuid();
var fresh = Guid.NewGuid();
var id = Guid.NewGuid();
string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
string pre = new('A',64), bag = new('B',64), after = new('C',64), slot = new('D',64);
int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    checks++;
}
void Reject(Action f, string name)
{
    try { f(); }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException)
    { Check(true,name); return; }
    throw new Exception(name);
}
StashLedger Open(bool bootstrap = false) => StashLedger.OpenOrCreate(root,campaign,profile,secret,bootstrap);
var file = Path.Combine(root,campaign.ToString("N"),"ledger.bin");
bool Empty(StashLedger l) => l.Snapshot.Revision == 1 && !l.Snapshot.Items.Any();
using (var l = Open(true))
{
    Check(Empty(l) && l.Receipt == null,"new ledger empty, revision 1");
    Reject(() => Open(), "another writer excluded");
    Reject(() => l.Begin(id,origin,pre,bag,bag),"zero bag delta");
    Check(l.Begin(id,origin,pre,bag,after) && Empty(l),"intent durable without credit");
}
using (var l = Open())
{
    Check(l.Receipt.Phase == DepositPhase.Intent && !l.Begin(id, origin, pre, bag, after),"interrupted intent never dispatches twice");
    Reject(() => l.Begin(id,origin,slot,bag,after),"same ID with different preimage");
    Reject(() => l.Begin(Guid.NewGuid(),origin,pre,bag,after),"new ID during pending operation");
    Reject(() => l.Removed(id,fresh,after),"fresh process cannot infer lost removal");
    Reject(() => l.Removed(id,origin,bag),"incorrect observed bag");
    Reject(() => l.Saved(id,origin,after,slot),"save before native readback");
    Reject(() => l.Commit(id,fresh,after,slot),"commit before save");
    Check(l.Removed(id,origin,after) && !l.Removed(id,origin,after) && Empty(l),"verified removal is idempotent and leaves stash empty");
}
using (var l = Open())
{
    Reject(() => l.Saved(id,origin,after,pre),"old save rejected");
    Reject(() => l.Saved(id,fresh,after,slot),"fresh process cannot invent missing original save evidence");
    Check(l.Saved(id,origin,after,slot) && !l.Saved(id,origin,after,slot) && Empty(l),"sealed save does not credit");
    Reject(() => l.Commit(id,origin,after,slot),"original process cannot attest reload");
}
using (var l = Open())
{
    Reject(() => l.Commit(Guid.NewGuid(),fresh,after,slot),"different operation proof");
    Reject(() => l.Commit(id,fresh,after,pre),"wrong reloaded checkpoint");
    Check(l.Commit(id,fresh,after,slot),"matching fresh verification credits");
}
File.WriteAllBytes(file + ".interrupted.pending", new byte[]{1});
using (var l = Open())
{
    Check(l.Receipt.Phase == DepositPhase.Committed && l.Snapshot.Revision == 2 &&
        l.Snapshot.Items.Single() == new StashItem(23204,1),"restart restores exact single matching credit");
    byte[] original = File.ReadAllBytes(file);
    Check(!l.Commit(id,Guid.NewGuid(),after,slot) && original.SequenceEqual(File.ReadAllBytes(file)),"lost reply replay cannot change ledger");
    Check(!l.Begin(id,fresh,pre,bag,after),"repeat same intent after restart cannot remove again");
    Reject(() => l.Begin(Guid.NewGuid(),fresh,pre,bag,after),"first pilot refuses second transaction");
    byte[] bad=(byte[])original.Clone();bad[^1]^=1;
    File.WriteAllBytes(file,bad);
    Reject(() => l.Commit(id,fresh,after,slot),"live disk corruption detected on commit attempt");
    File.WriteAllBytes(file,original);
    Reject(() => l.Commit(id,fresh,after,slot),"faulted writer must reopen");
    File.WriteAllBytes(file,bad);
}
Reject(() => Open(true),"corrupt ledger cannot be recreated on bootstrap");
Console.WriteLine($"{checks} synthetic transaction checks passed.");
CrashBoundaries.Verify(Path.Combine(root, "separate-process"));
