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

internal enum WithdrawalPhase : byte { Reserved = 1, Saved, Finalized }

// This format has exactly one paired recipient and one item (23204, quantity one).
// A grant request names the native preimage and predicted bag before authorization.
internal sealed record WithdrawalReceipt(Guid Id, Guid Recipient, Guid OriginProcess,
    string BeforeSlot, string BeforeBag, string AfterBag, string SavedSlot, Guid FreshProcess,
    WithdrawalPhase Phase, Guid ReplayProcess = default);

internal sealed class StashLedger : IDisposable
{
    private sealed record Image(DepositReceipt Deposit, WithdrawalReceipt Withdrawal);
    private const uint DepositMagic = 0x02534857u;
    private const uint WithdrawalMagic = 0x03534857u;
    private const uint ReplayMagic = 0x04534857u;
    private readonly Guid campaign;
    private bool unavailable;
    internal DepositReceipt Receipt { get; private set; }
    internal WithdrawalReceipt Withdrawal { get; private set; }
    internal int Available => Receipt?.Phase == DepositPhase.Committed && Withdrawal == null ? 1 : 0;
    internal int Reserved => Withdrawal != null && Withdrawal.Phase != WithdrawalPhase.Finalized ? 1 : 0;
    internal int Finalized => Withdrawal?.Phase == WithdrawalPhase.Finalized ? 1 : 0;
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
                ledger.Publish(new Image(null, null), true);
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
    private void Accept(Image image)
    {
        Receipt = image.Deposit;
        Withdrawal = image.Withdrawal;
        int revision = Receipt?.Phase != DepositPhase.Committed ? 1 :
            Withdrawal == null ? 2 : Withdrawal.Phase == WithdrawalPhase.Finalized ? 4 : 3;
        Snapshot = new StashSnapshot(campaign, revision,
            Available == 1 ? new[] { new StashItem(23204, 1) } : Array.Empty<StashItem>());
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

    private static void Validate(Image image)
    {
        Validate(image.Deposit);
        var row = image.Withdrawal;
        if (row == null) return;
        if (image.Deposit?.Phase != DepositPhase.Committed || row.Id == Guid.Empty ||
            row.Id == image.Deposit.Id || row.Recipient == Guid.Empty || row.OriginProcess == Guid.Empty ||
            row.ReplayProcess == row.OriginProcess ||
            !Enum.IsDefined(typeof(WithdrawalPhase), row.Phase) ||
            !Digest(row.BeforeSlot) || !Digest(row.BeforeBag) || !Digest(row.AfterBag) ||
            row.BeforeBag == row.AfterBag ||
            (row.Phase >= WithdrawalPhase.Saved
                ? !Digest(row.SavedSlot) || row.BeforeSlot == row.SavedSlot
                : row.SavedSlot != null) ||
            (row.Phase == WithdrawalPhase.Finalized
                ? row.FreshProcess == Guid.Empty || row.FreshProcess == row.OriginProcess || row.FreshProcess == row.ReplayProcess
                : row.FreshProcess != Guid.Empty))
            throw new InvalidDataException("Invalid or unfunded withdrawal receipt");
    }

    private Image Read()
    {
        CheckParents(Path.GetDirectoryName(ledgerPath));
        CheckFile(ledgerPath);
        using var file = new FileStream(ledgerPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length < 53 || file.Length > 512) throw new InvalidDataException("Invalid stash ledger size");
        using var input = new BinaryReader(file);
        var bytes = input.ReadBytes((int)file.Length - 32);
        if (!CryptographicOperations.FixedTimeEquals(input.ReadBytes(32), HMACSHA256.HashData(key, bytes)))
            throw new InvalidDataException("Invalid deposit ledger integrity or pairing");
        using var data = new BinaryReader(new MemoryStream(bytes, false));
        uint magic = data.ReadUInt32();
        if ((magic != DepositMagic && magic != WithdrawalMagic && magic != ReplayMagic) || new Guid(data.ReadBytes(16)) != campaign)
            throw new InvalidDataException("Unsupported stash ledger version or incorrect campaign");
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
        WithdrawalReceipt withdrawal = null;
        if (magic == WithdrawalMagic || magic == ReplayMagic)
        {
            string Hash() => Convert.ToHexString(data.ReadBytes(32));
            Guid Key() => new Guid(data.ReadBytes(16));
            var status = (WithdrawalPhase)data.ReadByte();
            withdrawal = new WithdrawalReceipt(Key(), Key(), Key(), Hash(), Hash(), Hash(),
                status >= WithdrawalPhase.Saved ? Hash() : null,
                status == WithdrawalPhase.Finalized ? Key() : Guid.Empty, status);
            if (magic == ReplayMagic)
            {
                Guid replay = Key();
                if (replay == Guid.Empty) throw new InvalidDataException("Missing replay process");
                withdrawal = withdrawal with { ReplayProcess = replay };
            }
        }
        if (data.BaseStream.Position != bytes.Length) throw new InvalidDataException("Trailing ledger bytes");
        var image = new Image(entry, withdrawal);
        Validate(image);
        return image;
    }

    private void Publish(Image image, bool create)
    {
        Validate(image);
        var entry = image.Deposit;
        var withdrawal = image.Withdrawal;
        using var data = new MemoryStream();
        using (var w = new BinaryWriter(data, Encoding.UTF8, true))
        {
            uint magic = withdrawal == null ? DepositMagic : WithdrawalMagic;
            if (withdrawal != null && withdrawal.ReplayProcess != Guid.Empty) magic = ReplayMagic;
            w.Write(magic);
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
            if (withdrawal != null)
            {
                w.Write((byte)withdrawal.Phase);
                w.Write(withdrawal.Id.ToByteArray());
                w.Write(withdrawal.Recipient.ToByteArray());
                w.Write(withdrawal.OriginProcess.ToByteArray());
                w.Write(Convert.FromHexString(withdrawal.BeforeSlot));
                w.Write(Convert.FromHexString(withdrawal.BeforeBag));
                w.Write(Convert.FromHexString(withdrawal.AfterBag));
                if (withdrawal.SavedSlot != null) w.Write(Convert.FromHexString(withdrawal.SavedSlot));
                if (withdrawal.Phase == WithdrawalPhase.Finalized) w.Write(withdrawal.FreshProcess.ToByteArray());
                if (withdrawal.ReplayProcess != Guid.Empty) w.Write(withdrawal.ReplayProcess.ToByteArray());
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
            if (new Image(Receipt, Withdrawal) != Read()) throw new IOException("Ledger changed during Host ownership");
        }
        catch { unavailable = true; throw; }
    }

    private bool Advance(DepositReceipt next) => Advance(new Image(next, Withdrawal));

    private bool Advance(Image next)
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

    internal bool Reserve(Guid id, Guid recipient, Guid originProcess, string beforeSlot,
        string beforeBag, string afterBag)
    {
        lock (lease)
        {
            CheckCurrent();
            var row = new WithdrawalReceipt(id, recipient, originProcess, beforeSlot, beforeBag,
                afterBag, null, Guid.Empty, WithdrawalPhase.Reserved);
            var next = new Image(Receipt, row);
            Validate(next);
            if (Withdrawal == null) return Advance(next);
            if (Withdrawal.Id != id || Withdrawal.Recipient != recipient ||
                Withdrawal.OriginProcess != originProcess || Withdrawal.BeforeSlot != beforeSlot ||
                Withdrawal.BeforeBag != beforeBag || Withdrawal.AfterBag != afterBag)
                throw new InvalidOperationException("Withdrawal conflicts with the recorded reservation");
            return false;
        }
    }

    private WithdrawalReceipt MatchWithdrawal(Guid id, Guid recipient, string observedBag)
    {
        CheckCurrent();
        if (Withdrawal == null || Withdrawal.Id != id || Withdrawal.Recipient != recipient ||
            Withdrawal.AfterBag != observedBag)
            throw new InvalidOperationException("Withdrawal receipt, recipient or bag mismatch");
        return Withdrawal;
    }

    // The original reservation owns the replay. A reconnect can retransmit the same
    // permission, but a later process cannot consume a second replay allowance.
    internal bool AuthorizeReplay(Guid id, Guid recipient, Guid origin, string slot,
        string beforeBag, string afterBag, Guid replay)
    {
        lock (lease)
        {
            var row = MatchWithdrawal(id, recipient, afterBag);
            if (row.Phase != WithdrawalPhase.Reserved || row.OriginProcess != origin ||
                row.BeforeSlot != slot || row.BeforeBag != beforeBag || replay == Guid.Empty || replay == origin)
                return false;
            if (row.ReplayProcess != Guid.Empty) return row.ReplayProcess == replay;
            return Advance(new Image(Receipt, row with { ReplayProcess = replay }));
        }
    }

    internal bool SealWithdrawalSave(Guid id, Guid recipient, Guid originProcess,
        string observedBag, string savedSlot)
    {
        lock (lease)
        {
            var row = MatchWithdrawal(id, recipient, observedBag);
            Guid writer = row.ReplayProcess == Guid.Empty ? row.OriginProcess : row.ReplayProcess;
            if (originProcess != writer || !Digest(savedSlot) || savedSlot == row.BeforeSlot ||
                (row.SavedSlot != null && row.SavedSlot != savedSlot))
                throw new InvalidOperationException("Withdrawal save generation or origin mismatch");
            return row.Phase == WithdrawalPhase.Reserved && Advance(new Image(Receipt,
                row with { Phase = WithdrawalPhase.Saved, SavedSlot = savedSlot }));
        }
    }

    internal bool FinalizeWithdrawal(Guid id, Guid recipient, Guid freshProcess,
        string observedBag, string loadedSlot)
    {
        lock (lease)
        {
            var row = MatchWithdrawal(id, recipient, observedBag);
            if (row.Phase < WithdrawalPhase.Saved || row.SavedSlot != loadedSlot ||
                freshProcess == Guid.Empty || freshProcess == row.OriginProcess || freshProcess == row.ReplayProcess)
                throw new InvalidOperationException("Withdrawal requires a fresh verified native load");
            // A later fresh process may replay the same proven save. Preserve the first verifier identity.
            return row.Phase == WithdrawalPhase.Saved && Advance(new Image(Receipt,
                row with { Phase = WithdrawalPhase.Finalized, FreshProcess = freshProcess }));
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
