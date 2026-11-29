using HerosAdventureCoop.Stash;
using System.Security.Cryptography;

string root = Path.GetFullPath(args.Single());
if (Directory.Exists(root)) throw new Exception("Fresh fixture path required");
string profile = Path.Combine(root, "test-profile");
string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
Guid campaign = Guid.NewGuid();
int checks = 0;
void Pass(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    checks++;
}
void Reject(Action operation, string name)
{
    try { operation(); } catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ArgumentException) {
        Pass(true, name);
        return;
    }
    throw new Exception("Accepted " + name);
}
StashLedger Open(bool bootstrap = false) => StashLedger.OpenOrCreate(root, campaign, profile, token, bootstrap);
string path = Path.Combine(root, campaign.ToString("N"), "ledger.bin");
Reject(() => Open(), "unknown campaign requires explicit creation");
using (var host = Open(true))
{
    Pass(host.Snapshot.CampaignId == campaign && host.Snapshot.Revision == 1 && host.Snapshot.Items.Count == 0, "new paired campaign empty at revision one");
    Reject(() => Open(true), "second Host writer excluded");
    host.CommitSynthetic(1, new StashItem(23204, 9));
    Pass(host.Snapshot.Revision == 2 && host.Snapshot.Items.Single().Quantity == 9, "synthetic Host commit is monotonic");
    Reject(() => host.CommitSynthetic(1), "stale expected revision");
    Reject(() => host.CommitSynthetic(2, new StashItem(1, 2)), "unsupported template");
    Reject(() => host.CommitSynthetic(2, new StashItem(23204, 0)), "zero quantity");
    Reject(() => host.CommitSynthetic(2, new StashItem(23204, 1000000)), "out of bounds quantity");
    Reject(() => host.CommitSynthetic(2, new StashItem(23204, 1), new StashItem(23204, 2)), "duplicate template");
    Reject(() => host.CommitSynthetic(2, new StashItem(27103, 1), new StashItem(23204, 2)), "unordered templates");
}
byte[] original = File.ReadAllBytes(path);
File.WriteAllBytes(path + "." + Guid.NewGuid().ToString("N") + ".pending", original.Take(11).ToArray());
using (var host = Open())
    Pass(host.Snapshot.Revision == 2 && host.Snapshot.Items.Single() == new StashItem(23204, 9), "restart ignores interrupted uncommitted bytes and restores old committed fixture");
Reject(() => StashLedger.OpenOrCreate(root, campaign, profile, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), true), "invalid token cannot reopen or replace ledger");
Reject(() => StashLedger.OpenOrCreate(root, campaign, profile+"-other", token, true), "other Host profile cannot open ledger");
using (var other = StashLedger.OpenOrCreate(root, Guid.NewGuid(), profile, token, true))
    Pass(other.Snapshot.Items.Count == 0 && other.Snapshot.CampaignId != campaign, "different campaign cannot read original fixture");
Pass(File.ReadAllBytes(path).SequenceEqual(original), "rejected operations preserve exact ledger bytes");
var bad = original.ToArray();
bad[bad.Length - 1] ^= 1;
File.WriteAllBytes(path, bad);
Reject(() => Open(true), "checksum failure rejects explicit bootstrap");
Pass(File.ReadAllBytes(path).SequenceEqual(bad), "corrupt evidence retained intact");
File.Move(path, path+".corrupt");
Reject(() => Open(true), "existing campaign with missing primary stays closed");
Directory.Move(Path.GetDirectoryName(path)!, Path.GetDirectoryName(path)!+".retained");
Reject(() => Open(true), "owner marker prevents recreation when directory is lost");
Console.WriteLine($"{checks} synthetic storage checks passed");
