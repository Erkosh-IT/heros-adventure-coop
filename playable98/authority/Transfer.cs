using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HerosAdventureCoop.Stash;

internal sealed record BagIntent(Guid Writer, string Slot, string Before, string After, int Count);
internal sealed record BagSave(string Slot, string Bag);

internal interface ITransferBag
{
    Guid ProcessId { get; }
    int? Count { get; }
    BagIntent Prepare(bool deposit, int quantity);
    void Apply(Guid receipt, bool deposit, int quantity, BagIntent expected, Action recordApplied);
    BagSave Saved(Guid receipt);
    bool VerifyFresh(BagIntent intent, BagSave saved);
}

internal interface INativeEligibility
{
    bool CanPrepare(bool deposit, int quantity, out string reason);
}

internal interface IStashItemName { string ItemName { get; } }

// The item ID is fixed by the protocol version. A new native item needs its own validation.
internal sealed record Transfer(Guid Id, bool Host, bool Deposit, int Quantity, long AtRevision, BagIntent Intent)
{
    internal const int Item = 23204, Limit = 999999;
    internal static bool Hash(string s) => s?.Length == 64 && s.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal static bool IdText(string s, out Guid g) => Guid.TryParseExact(s, "N", out g) && g != Guid.Empty;
    internal bool Valid => Id != Guid.Empty && AtRevision > 0 && Quantity is > 0 and <= Limit &&
        Intent != null && Intent.Writer != Guid.Empty && Hash(Intent.Slot) && Hash(Intent.Before) && Hash(Intent.After) &&
        Intent.Before != Intent.After && Intent.Count is >= 0 and <= Limit &&
        (Deposit ? Intent.Count >= Quantity : Intent.Count <= Limit - Quantity);
    internal string Pack() => FormattableString.Invariant($"{(Host?"H":"J")}/{(Deposit?"D":"W")}/{Item}/{Quantity}/{AtRevision}/{Intent.Writer:N}/{Intent.Count}/{Intent.Slot}/{Intent.Before}/{Intent.After}");
    internal static Transfer Unpack(Guid id, string text)
    {
        string[] p = text.Split('/');
        if (p.Length != 10 || p[0] is not ("H" or "J") || p[1] is not ("D" or "W") ||
            p[2] != "23204" || !int.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out int quantity) ||
            !long.TryParse(p[4], NumberStyles.None, CultureInfo.InvariantCulture, out long revision) ||
            !IdText(p[5], out var writer) || !int.TryParse(p[6], NumberStyles.None, CultureInfo.InvariantCulture, out int count))
            throw new InvalidDataException("Invalid transfer request");
        var t = new Transfer(id, p[0]=="H", p[1]=="D", quantity, revision, new BagIntent(writer,p[7],p[8],p[9],count));
        if (!t.Valid || t.Pack()!=text) throw new InvalidDataException("Invalid native preimage");
        return t;
    }
    internal bool Accepts(BagSave save) => save != null && Hash(save.Slot) && save.Slot != Intent.Slot && save.Bag == Intent.After;
    internal string Description => $"{(Host?"Host":"Join")} {(Deposit?"deposit":"withdrawal")} × {Quantity}";
}
