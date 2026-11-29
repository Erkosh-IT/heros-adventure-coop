using System.Text.Json.Nodes;
using HerosAdventureCoop;
using HerosAdventureCoop.Net;

string root = args[0];
string campaign = args[1];
const long oldReceipt = 5323132433731972712;
const long bushReceipt = 73026;
var stove = Catalog.All.Single(row => row.Map == 1301 && row.Building == 11);
var bush = Catalog.All.Single(row => row.Map == 1400 && row.Building == 6);
string archived = Path.Combine(root, "archived");
string folder = Path.Combine(archived, "coop-pickup", campaign);
string oldHost = Path.Combine(folder, "host.json");
string oldJoin = Path.Combine(folder, "join.json");
string bushJoin = Path.Combine(folder, "map-1400-building-6-join.json");
byte[] hostBytes = File.ReadAllBytes(oldHost);
byte[] joinBytes = File.ReadAllBytes(oldJoin);

foreach (int actor in new[]{0, 1})
{
    using var legacy = new PickupJournal(archived, campaign, actor, stove);
    var active = legacy.Current;
    Check(active.Actor == actor && active.Winner == 0 && active.Receipt == oldReceipt &&
        active.Schema == 1 && active.ObjectIdentity == null && active.Phase == PickupPhase.Collected &&
        active.Native == (actor == 0 ? NativeReceipt.Granted : NativeReceipt.Marked), "Archived stove receipt mismatch");
    using var other = new PickupJournal(archived, campaign, actor, bush);
    Check(other.Current.Phase == PickupPhase.Free && other.Current.Receipt == 0 && other.Current.Schema == 2,
        "New forest building inherited the stove claim");
    var claim = other.Current with {Phase = PickupPhase.Collected, Winner = 1, Receipt = bushReceipt,
        Before = 0, Intent = actor == 1, Native = actor == 1 ? NativeReceipt.Granted : NativeReceipt.Marked};
    other.Save(claim);
    ExpectInvalid(() => other.Save(claim with {Receipt = bushReceipt + 1}));
    ExpectInvalid(() => other.Save(claim with {Phase = PickupPhase.Reserved}));
    ExpectInvalid(() => other.Save(claim with {ObjectIdentity = "wrong-object"}));
    Check(other.Current == claim && legacy.Current == active, "Rejected transition changed another journal");
}
Check(hostBytes.SequenceEqual(File.ReadAllBytes(oldHost)) && joinBytes.SequenceEqual(File.ReadAllBytes(oldJoin)),
    "Native legacy source copies changed");
Console.WriteLine("PASS 0.9.1 opened both actual archived 0.9.0 stove receipts; object and role isolation retained stove bytes");
foreach (int actor in new[]{0, 1})
{
    using var reopened = new PickupJournal(archived, campaign, actor, bush);
    Check(reopened.Current.Receipt == bushReceipt && reopened.Current.Winner == 1 &&
        reopened.Current.Phase == PickupPhase.Collected &&
        reopened.Current.Native == (actor == 1 ? NativeReceipt.Granted : NativeReceipt.Marked),
        "Forest receipt lost or crossed role/object");
}
Console.WriteLine("PASS independent forest receipts reopened for both roles; conflicting receipts, identity changes and rollback rejected");

// Put invalid bytes only into disposable directories, preserving both intact samples.
foreach (string mutation in new[]{"WrongSchema", "WrongObject", "StoveAsBush", "BushAsStove"})
{
    string fixture = Path.Combine(root, mutation);
    string dest = Path.Combine(fixture, "coop-pickup", campaign);
    Directory.CreateDirectory(dest);
    var body = JsonNode.Parse(File.ReadAllText(mutation == "StoveAsBush" ? oldJoin : bushJoin))!.AsObject();
    if (mutation == "WrongSchema") body["Schema"] = 1;
    if (mutation == "WrongObject") body["ObjectIdentity"] = "1301/11/xianglu1_2_2/2/2/0/23204/2";
    var target = mutation == "BushAsStove" ? stove : bush;
    string file = Path.Combine(dest, target == stove ? "join.json" : Path.GetFileName(bushJoin));
    File.WriteAllText(file, body.ToJsonString());
    byte[] before = File.ReadAllBytes(file);
    ExpectInvalid(() => { using var ignored = new PickupJournal(fixture, campaign, 1, target); });
    Check(before.SequenceEqual(File.ReadAllBytes(file)), "Refusal modified the invalid input");
}
Console.WriteLine("PASS wrong schema, mismatched forest identity and exchanged stove/bush files all rejected on open");

// Create fresh, test-only journal state via the candidate's production writer;
// a second executable opens it using the 0.9.0 implementation.
foreach (int actor in new[]{0, 1})
{
    using var fresh = new PickupJournal(Path.Combine(root, "forward"), campaign, actor, stove);
    fresh.Save(fresh.Current with {Phase = PickupPhase.Collected, Winner = 1, Receipt = 73027,
        Intent = actor == 1, Native = actor == 1 ? NativeReceipt.Granted : NativeReceipt.Marked, Before = 0});
}
Console.WriteLine("PASS 0.9.1 wrote new stove receipts to the schema-1 paths");

static void Check(bool ok, string why) { if (!ok) throw new InvalidDataException(why); }
static void ExpectInvalid(Action operation)
{
    try { operation(); }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("Invalid journal unexpectedly accepted");
}
