using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using HerosAdventureCoop.Stash;

// No game code. The child is killed only after the selected ledger publication returns.
string pre = new('1', 64), before = new('2', 64), after = new('3', 64), slot = new('4', 64);
if (args.Length > 0 && args[0] == "--writer")
{
    string folder = args[1];
    Guid campaignId = Guid.Parse(args[3]), tx = Guid.Parse(args[4]), actor = Guid.Parse(args[5]),
        process = Guid.Parse(args[6]), fresh = Guid.Parse(args[7]);
    using var journal = StashLedger.OpenOrCreate(folder, campaignId, folder, Console.ReadLine(), false);
    bool changed = args[2] switch
    {
        "Reserved" => journal.Reserve(tx, actor, process, pre, before, after),
        "Saved" => journal.SealWithdrawalSave(tx, actor, process, after, slot),
        "Finalized" => journal.FinalizeWithdrawal(tx, actor, fresh, after, slot),
        _ => throw new ArgumentException("Unknown writer phase")
    };
    if (!changed) throw new Exception("No publication");
    Console.WriteLine(args[2]);
    Console.Out.Flush();
    Thread.Sleep(Timeout.Infinite);
    return;
}

string root = Path.GetFullPath(args[0]), legacyDll = Path.GetFullPath(args[1]);
if (Directory.Exists(root) || !File.Exists(legacyDll)) throw new ArgumentException("Expected fresh fixture and built legacy helper");
string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
var campaign = Guid.NewGuid();
var id = Guid.NewGuid();
var recipient = Guid.NewGuid();
var origin = Guid.NewGuid();
var reload = Guid.NewGuid();
var file = Path.Combine(root, campaign.ToString("N"), "ledger.bin");
int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
    Console.WriteLine("PASS " + name);
}
void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException)
    { Check(true, name); return; }
    throw new Exception("Accepted " + name);
}
StashLedger Open() => StashLedger.OpenOrCreate(root, campaign, root, token, false);
bool Reserve(StashLedger l) => l.Reserve(id, recipient, origin, pre, before, after);
bool Save(StashLedger l) => l.SealWithdrawalSave(id, recipient, origin, after, slot);
bool FinalizeReceipt(StashLedger l) => l.FinalizeWithdrawal(id, recipient, reload, after, slot);
bool Counts(StashLedger l, int available, int reserved, int finalized, int revision) =>
    l.Available == available && l.Reserved == reserved && l.Finalized == finalized &&
    l.Snapshot.Revision == revision && l.Snapshot.Items.Sum(i => i.Quantity) == available;
Process Run(string dll, params string[] childArgs)
{
    var psi = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
    psi.ArgumentList.Add(dll);
    foreach (string value in childArgs) psi.ArgumentList.Add(value);
    var child = Process.Start(psi)!;
    child.StandardInput.WriteLine(token);
    child.StandardInput.Close();
    return child;
}
void CrashWriter(string phase)
{
    using var child = Run(Assembly.GetExecutingAssembly().Location, "--writer",root,phase,
        campaign.ToString(),id.ToString(),recipient.ToString(),origin.ToString(),reload.ToString());
    try
    {
        var ready = child.StandardOutput.ReadLineAsync();
        if (!ready.Wait(15000) || ready.Result != phase) throw new Exception("Writer failed " + phase);
    }
    finally
    {
        if (!child.HasExited) child.Kill();
        if (!child.WaitForExit(15000)) throw new Exception("Writer did not terminate");
    }
}
using (var fresh = StashLedger.OpenOrCreate(root + "-empty",campaign,root,token,true))
    Reject(() => Reserve(fresh), "unfunded withdrawal rejected");
using (var old = Run(legacyDll,root,campaign.ToString(),"fund"))
    Check(old.WaitForExit(15000) && old.ExitCode == 0, "0.9.5 writer produced committed deposit");
DepositReceipt funded;
var v2 = File.ReadAllBytes(file);
using (var l = Open())
{
    funded = l.Receipt;
    Check(Counts(l,1,0,0,2) && funded.Phase == DepositPhase.Committed, "legacy committed credit recognized");
    Check(v2.SequenceEqual(File.ReadAllBytes(file)), "opening old ledger leaves its bytes unchanged");
    Reject(() => l.Reserve(id,recipient,origin,pre,before,before),"unchanged bag proof rejected");
}
CrashWriter("Reserved");
using (var l = Open())
{
    Check(l.Receipt == funded && Counts(l,0,1,0,3), "killed Host reservation persists before authorization");
    Check(!Reserve(l), "pending retry reuses original receipt");
    Reject(() => l.Reserve(Guid.NewGuid(),recipient,origin,pre,before,after),"concurrent different request rejected");
    Reject(() => l.Reserve(id,recipient,Guid.NewGuid(),pre,before,after),"restarted Join cannot replace originating request");
    Reject(() => l.Reserve(id,recipient,origin,slot,before,after),"conflicting before-slot rejected");
    Reject(() => FinalizeReceipt(l),"in-memory grant cannot finalize");
    Reject(() => l.SealWithdrawalSave(id,recipient,origin,after,pre),"unchanged save rejected");
    Reject(() => l.SealWithdrawalSave(id,Guid.NewGuid(),origin,after,slot),"wrong recipient rejected");
    Reject(() => l.SealWithdrawalSave(id,recipient,Guid.NewGuid(),after,slot),"wrong saving process rejected");
    Reject(() => l.SealWithdrawalSave(id,recipient,origin,before,slot),"wrong saved bag rejected");
}
var v3 = File.ReadAllBytes(file);
using (var old = Run(legacyDll,root,campaign.ToString(),"read"))
    Check(old.WaitForExit(15000) && old.ExitCode == 0 &&
        old.StandardOutput.ReadToEnd().Trim() == "legacy storage refused" && v3.SequenceEqual(File.ReadAllBytes(file)),
        "0.9.5 refuses reserved storage without rollback");
CrashWriter("Saved");
using (var l = Open())
{
    Check(Counts(l,0,1,0,3) && l.Withdrawal.SavedSlot == slot,"killed Host retains save attestation and reservation");
    Check(!Save(l),"lost save confirmation can be replayed");
    Reject(() => l.FinalizeWithdrawal(id,recipient,origin,after,slot),"granting process cannot verify fresh load");
    Reject(() => l.FinalizeWithdrawal(id,recipient,reload,after,pre),"wrong reloaded slot stays held");
    Reject(() => l.FinalizeWithdrawal(id,recipient,reload,before,slot),"wrong reloaded bag stays held");
}
CrashWriter("Finalized");
using (var l = Open())
{
    Check(l.Receipt == funded && l.Withdrawal.FreshProcess == reload && Counts(l,0,0,1,4),
        "killed Host after finalization preserves spent reservation and immutable credit");
    Check(!FinalizeReceipt(l) && !Save(l) && !Reserve(l),"lost final acknowledgment does not create another grant");
    Reject(() => l.Reserve(Guid.NewGuid(),recipient,origin,pre,before,after),"second withdrawal rejected");
}
var damaged = File.ReadAllBytes(file);
damaged[21] ^= 1;
File.WriteAllBytes(file, damaged);
Reject(() => Open(),"tampered receipt fails closed");
Check(damaged.SequenceEqual(File.ReadAllBytes(file)),"bad ledger preserved");
Console.WriteLine($"{checks} synthetic ledger checks passed; three independent writer terminations.");
