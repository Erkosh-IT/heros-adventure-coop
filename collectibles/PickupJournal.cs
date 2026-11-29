using System;
using System.IO;
using System.Text.Json;
using HerosAdventureCoop.Net;

namespace HerosAdventureCoop;

internal enum NativeReceipt { None, Granting, Granted, Marking, Marked }

internal sealed record Progress(int Schema, string Campaign, int Actor, bool Intent,
    PickupPhase Phase, int Winner, long Receipt, NativeReceipt Native, int Before, string ObjectIdentity = null)
{
    internal PickupRecord Claim => new(Phase, Winner, Receipt);
}

// One opt-in campaign token pairs exactly two game profiles. Keep this file
// outside the native slots so a restart cannot mint another authorization.
internal sealed class PickupJournal : IDisposable
{
    private readonly FileStream lease;
    private readonly string path;
    internal Progress Current { get; private set; }

    internal PickupJournal(string root, string campaign, int actor, CollectibleDefinition definition)
    {
        string folder = Path.Combine(root, "coop-pickup", campaign);
        Directory.CreateDirectory(folder);
        // The 0.9.0 files belong exclusively to this exact native reward.
        bool legacyStove = definition.Map == 1301 && definition.Building == 11 &&
            definition.Name == "xianglu1_2_2" && definition.Item == 23204 && definition.Quantity == 2 &&
            definition.X == 2 && definition.Y == 2 && definition.Z == 0;
        string identity = legacyStove ? null : FormattableString.Invariant(
            $"{definition.Map}/{definition.Building}/{definition.Name}/{definition.X}/{definition.Y}/{definition.Z}/{definition.Item}/{definition.Quantity}");
        string file = actor == 0 ? "host.json" : "join.json";
        if (!legacyStove)
            file = FormattableString.Invariant($"map-{definition.Map}-building-{definition.Building}-{file}");
        path = Path.Combine(folder, file);
        lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            Current = File.Exists(path)
                ? JsonSerializer.Deserialize<Progress>(File.ReadAllText(path))
                : new Progress(legacyStove ? 1 : 2, campaign, actor, false, PickupPhase.Free, -1, 0, NativeReceipt.None, -1, identity);
            if (Current == null || Current.Campaign != campaign || Current.Actor != actor ||
                Current.ObjectIdentity != identity || Current.Schema != (legacyStove ? 1 : 2) || !Valid(Current))
                throw new InvalidDataException("Unexpected collectible identity or journal state.");
        }
        catch { lease.Dispose(); throw; }
    }

    private static bool Valid(Progress p)
    {
        if (!Enum.IsDefined(typeof(PickupPhase), p.Phase) ||
            !Enum.IsDefined(typeof(NativeReceipt), p.Native)) return false;
        if (p.Phase == PickupPhase.Free)
            return p.Winner == -1 && p.Receipt == 0 && p.Native == NativeReceipt.None && p.Before == -1;
        if (p.Winner is < 0 or > 1 || p.Receipt <= 0) return false;
        if (p.Native == NativeReceipt.None) return p.Before == -1;
        bool personalGrant = p.Native == NativeReceipt.Granting || p.Native == NativeReceipt.Granted;
        return p.Before >= 0 && personalGrant == (p.Winner == p.Actor) &&
            (personalGrant ? p.Intent : p.Phase == PickupPhase.Collected);
    }

    internal void Save(Progress next)
    {
        if (next == Current) return;
        if (next.Actor != Current.Actor || next.Campaign != Current.Campaign || next.Schema != Current.Schema ||
            next.ObjectIdentity != Current.ObjectIdentity || !Valid(next) ||
            next.Phase < Current.Phase || (Current.Receipt != 0 &&
            (next.Receipt != Current.Receipt || next.Winner != Current.Winner)))
            throw new InvalidDataException("Conflicting shrine receipt.");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(output, next);
            output.Flush(true);
        }
        File.Move(temp, path, true);
        Current = next;
    }

    public void Dispose() => lease.Dispose();
}
