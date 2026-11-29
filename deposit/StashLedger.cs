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

internal enum DepositPhase : byte { Intent = 1, Removed, Saved, Committed }

// Version 2 is a deliberately bounded Host-only pilot: one 23204, originally two, initially empty stash.
internal sealed record DepositReceipt(Guid Id, Guid OriginProcess, string BeforeSlot, string BeforeBag,
    string AfterBag, string SavedSlot, DepositPhase Phase);

internal sealed class StashLedger : IDisposable
{
    private readonly Guid campaign;
    private bool unavailable;
    internal DepositReceipt Receipt { get; private set; }
    private readonly FileStream lease;
    private readonly string ledgerPath;
    private readonly byte[] key;
    internal StashSnapshot Snapshot { get; private set; }

    private StashLedger(FileStream lease, string ledgerPath, byte[] key, Guid campaign)
    {
        this.campaign = campaign;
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
            Encoding.UTF8.GetBytes("Hero.coop.stash.deposit.ledger.v2|" + campaignId.ToString("N") + "|" + profile));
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
        var ledger = new StashLedger(lease, Path.Combine(folder, "ledger.bin"), key, campaignId);
        try
        {
            if (lease.Length != 0) throw new InvalidDataException("Invalid ownership file");
            if (create)
            {
                if (Directory.Exists(folder)) throw new IOException("Campaign appeared during creation");
                Directory.CreateDirectory(folder);
                ledger.Publish(null, true);
            }
            ledger.Accept(ledger.Read());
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

    // Only receipt state changes. Its terminal value *is* the single credit; one file
    // replacement publishes the terminal receipt and the corresponding revision.
    private void Accept(DepositReceipt entry)
    {
        Receipt = entry;
        bool credited = entry?.Phase == DepositPhase.Committed;
        Snapshot = new StashSnapshot(campaign, credited ? 2 : 1,
            credited ? new[] { new StashItem(23204, 1) } : Array.Empty<StashItem>());
    }

    private static bool Digest(string value) =>
        value?.Length == 64 && value.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'));

    private static void Validate(DepositReceipt entry)
    {
        if (entry == null) return;
        if (entry.Id == Guid.Empty || entry.OriginProcess == Guid.Empty ||
            !Enum.IsDefined(typeof(DepositPhase), entry.Phase) ||
            !Digest(entry.BeforeSlot) || !Digest(entry.BeforeBag) || !Digest(entry.AfterBag) ||
            entry.BeforeBag == entry.AfterBag ||
            (entry.Phase >= DepositPhase.Saved
                ? !Digest(entry.SavedSlot) || entry.SavedSlot == entry.BeforeSlot
                : entry.SavedSlot != null))
            throw new InvalidDataException("Invalid deposit receipt");
    }

    private DepositReceipt Read()
    {
        CheckParents(Path.GetDirectoryName(ledgerPath));
        CheckFile(ledgerPath);
        using var file = new FileStream(ledgerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is not (53 or 181 or 213)) throw new InvalidDataException("Invalid deposit ledger size");
        using var input = new BinaryReader(file);
        var bytes = input.ReadBytes((int)file.Length - 32);
        if (!CryptographicOperations.FixedTimeEquals(input.ReadBytes(32), HMACSHA256.HashData(key, bytes)))
            throw new InvalidDataException("Invalid deposit ledger integrity or pairing");
        using var data = new BinaryReader(new MemoryStream(bytes, false));
        if (data.ReadUInt32() != 0x02534857 || new Guid(data.ReadBytes(16)) != campaign)
            throw new InvalidDataException("Incorrect deposit file version or campaign");
        byte phase = data.ReadByte();
        DepositReceipt entry = null;
        if (phase != 0)
        {
            var id = new Guid(data.ReadBytes(16));
            var origin = new Guid(data.ReadBytes(16));
            string Hash() => Convert.ToHexString(data.ReadBytes(32));
            entry = new DepositReceipt(id, origin, Hash(), Hash(), Hash(),
                phase >= (byte)DepositPhase.Saved ? Hash() : null, (DepositPhase)phase);
            Validate(entry);
        }
        if (data.BaseStream.Position != bytes.Length) throw new InvalidDataException("Trailing ledger bytes");
        return entry;
    }

    private void Publish(DepositReceipt entry, bool create)
    {
        Validate(entry);
        using var data = new MemoryStream();
        using (var w = new BinaryWriter(data, Encoding.UTF8, true))
        {
            w.Write(0x02534857u);
            w.Write(campaign.ToByteArray());
            w.Write((byte)(entry?.Phase ?? 0));
            if (entry != null)
            {
                w.Write(entry.Id.ToByteArray());
                w.Write(entry.OriginProcess.ToByteArray());
                w.Write(Convert.FromHexString(entry.BeforeSlot));
                w.Write(Convert.FromHexString(entry.BeforeBag));
                w.Write(Convert.FromHexString(entry.AfterBag));
                if (entry.SavedSlot != null) w.Write(Convert.FromHexString(entry.SavedSlot));
            }
        }
        byte[] payload = data.ToArray();
        string temp = ledgerPath + "." + Guid.NewGuid().ToString("N") + ".pending";
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 4096, FileOptions.WriteThrough))
        {
            output.Write(payload);
            output.Write(HMACSHA256.HashData(key, payload));
            output.Flush(true);
        }
        if (create) File.Move(temp, ledgerPath);
        else File.Replace(temp, ledgerPath, null);
    }

    private void CheckCurrent()
    {
        if (unavailable) throw new InvalidOperationException("Reopen the Host ledger");
        try
        {
            if (Receipt != Read()) throw new IOException("Ledger changed during Host ownership");
        }
        catch { unavailable = true; throw; }
    }

    private bool Advance(DepositReceipt next)
    {
        try
        {
            Publish(next, false);
            if (Read() != next) throw new IOException("Publication could not be verified");
            Accept(next);
            return true;
        }
        catch { unavailable = true; throw; }
    }

    internal bool Begin(Guid id, Guid process, string beforeSlot, string beforeBag, string afterBag)
    {
        lock (lease)
        {
            CheckCurrent();
            var intent = new DepositReceipt(id, process, beforeSlot, beforeBag, afterBag, null, DepositPhase.Intent);
            Validate(intent);
            if (Receipt == null) return Advance(intent);
            if (Receipt.Id != id || Receipt.BeforeSlot != beforeSlot || Receipt.BeforeBag != beforeBag || Receipt.AfterBag != afterBag)
                throw new InvalidOperationException("Campaign already has a different deposit");
            return false;
        }
    }

    private DepositReceipt Match(Guid id, Guid process, string bag, bool fresh)
    {
        CheckCurrent();
        if (Receipt == null || Receipt.Id != id || process == Guid.Empty ||
            (Receipt.OriginProcess != process) != fresh || Receipt.AfterBag != bag)
            throw new InvalidOperationException("Deposit identity, process or native evidence mismatch");
        return Receipt;
    }

    internal bool Removed(Guid id, Guid process, string observedBag)
    {
        lock (lease)
        {
            var row = Match(id, process, observedBag, false);
            return row.Phase == DepositPhase.Intent && Advance(row with { Phase = DepositPhase.Removed });
        }
    }

    internal bool Saved(Guid id, Guid process, string observedBag, string savedSlot)
    {
        lock (lease)
        {
            var row = Match(id, process, observedBag, false);
            if (!Digest(savedSlot) || row.BeforeSlot == savedSlot || row.Phase < DepositPhase.Removed ||
                (row.SavedSlot != null && row.SavedSlot != savedSlot))
                throw new InvalidOperationException("Unverified or conflicting save checkpoint");
            return row.Phase == DepositPhase.Removed &&
                Advance(row with { Phase = DepositPhase.Saved, SavedSlot = savedSlot });
        }
    }

    internal bool Commit(Guid id, Guid freshProcess, string observedBag, string loadedSlot)
    {
        lock (lease)
        {
            var row = Match(id, freshProcess, observedBag, true);
            if (row.Phase < DepositPhase.Saved || row.SavedSlot != loadedSlot)
                throw new InvalidOperationException("Fresh reload does not match the sealed native save");
            return row.Phase == DepositPhase.Saved && Advance(row with { Phase = DepositPhase.Committed });
        }
    }

    public void Dispose()
    {
        lock (lease)
        {
            unavailable = true;
            CryptographicOperations.ZeroMemory(key);
            lease.Dispose();
        }
    }
}