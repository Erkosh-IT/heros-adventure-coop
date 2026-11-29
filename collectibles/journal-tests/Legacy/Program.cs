using HerosAdventureCoop;
using HerosAdventureCoop.Net;

foreach (int actor in new[]{0, 1})
{
    using var reopened = new PickupJournal(Path.Combine(args[0], "forward"), args[1], actor);
    var row = reopened.Current;
    if (row.Actor != actor || row.Schema != 1 || row.Phase != PickupPhase.Collected ||
        row.Winner != 1 || row.Receipt != 73027 || row.Before != 0 ||
        row.Native != (actor == 1 ? NativeReceipt.Granted : NativeReceipt.Marked))
        throw new InvalidDataException("Original journal reader did not restore the 0.9.1 stove receipt");
}
Console.WriteLine("PASS archived 0.9.0 journal source read both stove receipts written by 0.9.1");
