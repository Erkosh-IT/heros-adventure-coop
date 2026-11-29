using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HerosAdventureCoop.Stash;

internal sealed record StashItem(int ItemId, int Quantity);

internal sealed class StashSnapshot
{
    internal Guid CampaignId { get; }
    internal long Revision { get; }
    internal IReadOnlyList<StashItem> Items { get; }

    internal StashSnapshot(Guid campaignId, long revision, IEnumerable<StashItem> items)
    {
        if (campaignId == Guid.Empty || revision < 1 || items == null)
            throw new InvalidDataException("Invalid stash identity or revision");
        var rows = new List<StashItem>(2);
        int previous = 0;
        foreach (var row in items)
        {
            if (row == null || row.ItemId is not (23204 or 27103) ||
                row.ItemId <= previous || row.Quantity < 1 || row.Quantity > 999999)
                throw new InvalidDataException("Invalid or unordered stash row");
            rows.Add(row);
            previous = row.ItemId;
        }
        CampaignId = campaignId;
        Revision = revision;
        Items = rows.AsReadOnly();
    }
}

internal sealed class StashLedger : IDisposable
{
    private readonly FileStream lease;
    private readonly string ledgerPath;
    private readonly byte[] key;
    internal StashSnapshot Snapshot { get; private set; }

    private StashLedger(FileStream lease, string ledgerPath, byte[] key)
    {
        this.lease = lease;
        this.ledgerPath = ledgerPath;
        this.key = key;
    }

    // The caller supplies and checks the isolated native profile. Neither the ledger nor wire uses a Windows username as a peer identity.
    internal static StashLedger OpenOrCreate(string root, Guid campaignId, string hostProfile, string sessionToken, bool bootstrap)
    {
        if (campaignId == Guid.Empty || sessionToken?.Length != 32 || !sessionToken.All(Uri.IsHexDigit) ||
            !Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(hostProfile))
            throw new ArgumentException("Invalid stash pairing or storage root");
        var profile = Path.GetFullPath(hostProfile).TrimEnd('\\','/').ToUpperInvariant();
        var key = HMACSHA256.HashData(Convert.FromHexString(sessionToken),
            Encoding.UTF8.GetBytes("Hero.coop.stash.ledger.v1|" + campaignId.ToString("N") + "|" + profile));
        root = Path.GetFullPath(root);
        CheckParents(root);
        if (bootstrap) Directory.CreateDirectory(root);
        string folder = Path.Combine(root, campaignId.ToString("N"));
        string leasePath = folder + ".owner";
        CheckParents(folder);
        bool existingLease = File.Exists(leasePath);
        if (existingLease) CheckFile(leasePath);
        bool create = bootstrap && !existingLease && !Directory.Exists(folder) && !File.Exists(folder);
        if (!existingLease && !create) throw new InvalidDataException("Missing campaign ownership record");
        var lease = new FileStream(leasePath, create ? FileMode.CreateNew : FileMode.Open,
            FileAccess.ReadWrite, FileShare.None);
        var ledger = new StashLedger(lease, Path.Combine(folder, "ledger.bin"), key);
        try
        {
            if (lease.Length != 0) throw new InvalidDataException("Invalid ownership file");
            if (create)
            {
                if (Directory.Exists(folder)) throw new IOException("Campaign appeared during creation");
                Directory.CreateDirectory(folder);
                ledger.Publish(new StashSnapshot(campaignId, 1, Array.Empty<StashItem>()), true);
            }
            ledger.Snapshot = ledger.Read(campaignId);
            return ledger;
        }
        catch { ledger.Dispose(); throw; }
    }

    private static void CheckParents(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked stash directory");
    }

    private static void CheckFile(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Expected a regular stash file");
    }

    private StashSnapshot Read(Guid campaignId)
    {
        CheckParents(Path.GetDirectoryName(ledgerPath));
        CheckFile(ledgerPath);
        using var stream = new FileStream(ledgerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        // magic/version (4), Guid (16), revision (8), count (1), up to two 8-byte rows, HMAC (32)
        if (stream.Length < 61 || stream.Length > 77) throw new InvalidDataException("Invalid ledger length");
        using var reader = new BinaryReader(stream);
        var payload = reader.ReadBytes((int)stream.Length - 32);
        if (!CryptographicOperations.FixedTimeEquals(reader.ReadBytes(32), HMACSHA256.HashData(key, payload)))
            throw new InvalidDataException("Ledger integrity or pairing mismatch");
        using var data = new BinaryReader(new MemoryStream(payload, false));
        if (data.ReadUInt32() != 0x01534857 || new Guid(data.ReadBytes(16)) != campaignId)
            throw new InvalidDataException("Unknown ledger format or campaign");
        long revision = data.ReadInt64();
        int count = data.ReadByte();
        if (count > 2 || payload.Length != 29 + count * 8) throw new InvalidDataException("Invalid stash row count");
        var rows = new StashItem[count];
        for (int i = 0; i < count; i++) rows[i] = new StashItem(data.ReadInt32(), data.ReadInt32());
        return new StashSnapshot(campaignId, revision, rows);
    }

    private void Publish(StashSnapshot state, bool initial)
    {
        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, Encoding.UTF8, true))
        {
            writer.Write(0x01534857u);
            writer.Write(state.CampaignId.ToByteArray());
            writer.Write(state.Revision);
            writer.Write((byte)state.Items.Count);
            foreach (var row in state.Items) { writer.Write(row.ItemId); writer.Write(row.Quantity); }
        }
        var payload = data.ToArray();
        string temp = ledgerPath + "." + Guid.NewGuid().ToString("N") + ".pending";
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            output.Write(payload);
            output.Write(HMACSHA256.HashData(key, payload));
            output.Flush(true);
        }
        if (initial) File.Move(temp, ledgerPath);
        else File.Replace(temp, ledgerPath, null);
    }

#if STASH_LEDGER_FIXTURES
    // Compiled exclusively by ledger-tests. The game assembly has no revision-changing API.
    internal void CommitSynthetic(long expectedRevision, params StashItem[] rows)
    {
        if (lease.SafeFileHandle.IsClosed || expectedRevision != Snapshot.Revision)
            throw new InvalidOperationException("Closed or stale fixture transaction");
        var next = new StashSnapshot(Snapshot.CampaignId, checked(expectedRevision + 1), rows);
        Publish(next, false);
        Snapshot = Read(next.CampaignId);
    }
#endif
    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(key);
        lease.Dispose();
    }
}
