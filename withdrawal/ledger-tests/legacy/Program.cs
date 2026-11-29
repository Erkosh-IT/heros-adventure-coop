using HerosAdventureCoop.Stash;

var campaign = Guid.Parse(args[1]);
string root = args[0];
bool create = args[2] == "fund";
string key = Console.ReadLine();
if (!create)
{
    try
    {
        using var reopened = StashLedger.OpenOrCreate(root, campaign, root, key, false);
    }
    catch (InvalidDataException)
    {
        Console.WriteLine("legacy storage refused");
        return;
    }
    Environment.ExitCode = 1;
    return;
}
using var store = StashLedger.OpenOrCreate(root, campaign, root, key, create);
if (create)
{
    var tx = Guid.NewGuid();
    var process = Guid.NewGuid();
    string pre = new('A', 64), before = new('B', 64), after = new('C', 64), slot = new('D', 64);
    store.Begin(tx, process, pre, before, after);
    store.Removed(tx, process, after);
    store.Saved(tx, process, after, slot);
    store.Commit(tx, Guid.NewGuid(), after, slot);
}
if (store.Snapshot.Revision != 2 || store.Snapshot.Items.Single().Quantity != 1)
    throw new Exception("Legacy fixture did not observe the deposit");
