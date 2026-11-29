using System;
using System.IO;
using System.Text.Json;
using HerosAdventureCoop.Net;

namespace HerosAdventureCoop;

internal enum NativeReceipt { None, Granting, Granted, Marking, Marked }

internal sealed record Progress(int Schema, string Campaign, int Actor, bool Intent,
    PickupPhase Phase, int Winner, long Receipt, NativeReceipt Native, int Before)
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

    internal PickupJournal(string root, string campaign, int actor)
    {
        string folder = Path.Combine(root, "coop-pickup", campaign);
        Directory.CreateDirectory(folder);
        path = Path.Combine(folder, actor == 0 ? "host.json" : "join.json");
        lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            Current = File.Exists(path)
                ? JsonSerializer.Deserialize<Progress>(File.ReadAllText(path))
                : new Progress(1, campaign, actor, false, PickupPhase.Free, -1, 0, NativeReceipt.None, -1);
            if (Current == null || Current.Campaign != campaign || Current.Actor != actor || !Valid(Current))
                throw new InvalidDataException("Unrecognized shrine campaign journal.");
        }
        catch { lease.Dispose(); throw; }
    }

    private static bool Valid(Progress p)
    {
        if (p.Schema != 1 || !Enum.IsDefined(typeof(PickupPhase), p.Phase) ||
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
        if (next.Actor != Current.Actor || next.Campaign != Current.Campaign || !Valid(next) ||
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
