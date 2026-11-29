using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HerosAdventureCoop.Net;

namespace HerosAdventureCoop.Stash;

// Fail-closed item eligibility policy verified against ModShare.Runtime.dll WuLin.ItemType & GameData.ItemData.
// ALLOW: consumables/medicine/food, crafting materials/monster drops/recipes, martial manuals/books,
//        standard weapons/armor/accessories.
// BLOCK (fail-closed): quest/story/key/prop/map/special/chest/pet items, forbidden/equipped/forged items,
//                      unsellable (price <= 0) plot items, invalid IDs/counts.
internal static class StashItemPolicy
{
    internal const long EquipMask = 16351L;                   // Equip_Weapon (4063) | Equip_Armor (4096) | Equip_Amulet (8192)
    internal const long KungfuBookMask = 133677056L;          // KungfuBook_Outer | KungfuBook_Inner
    internal const long ConsumeableEdibleMask = 1744830496L;  // Fruit, Meal, Elixir, Medicine
    internal const long ConsumeableMaterialMask = 4512531012386816L; // Vege, Meat, Water, Herb, Ore, Wood, Hide, Seafood, Misc
    internal const long ConsumeableRecipeMask = 70368744177664L;     // Recipes

    internal const long AllowedMask = EquipMask | KungfuBookMask | ConsumeableEdibleMask | ConsumeableMaterialMask | ConsumeableRecipeMask;

    internal const long MiscQuestBit = 281474976710656L;        // ItemType.Misc_Quest
    internal const long MiscPropBit = 562949953421312L;         // ItemType.Misc_Prop
    internal const long MiscMapMask = 1125900175278080L;        // ItemType.Misc_Map
    internal const long ConsumeableSpecialBit = 35184372088832L;// ItemType.Consumeable_Special
    internal const long ConsumableChestMask = 9042383626829824L;// ItemType.Consumable_Chest
    internal const long EquipPetMask = 126100789566373888L;     // ItemType.Equip_Pet

    internal const long BlockedMask = MiscQuestBit | MiscPropBit | MiscMapMask | ConsumeableSpecialBit | ConsumableChestMask | EquipPetMask;

    internal static string Check(
        int itemId,
        long itemTypeBits,
        int count,
        int price,
        bool isForbidden,
        bool isEquipped,
        bool hasModifyData)
    {
        if (itemId <= 0) return "invalid-item-id";
        if (count <= 0) return "invalid-count";
        if (isForbidden) return "forbidden-item";
        if (isEquipped) return "equipped-item";
        if (hasModifyData) return "modified-item";
        if ((itemTypeBits & BlockedMask) != 0) return "blocked-quest-or-special-item";
        if ((itemTypeBits & AllowedMask) == 0) return "category-not-allowed";
        if (price <= 0) return "unsellable-plot-item";
        return null;
    }

    internal static bool IsAllowed(
        int itemId,
        long itemTypeBits,
        int count,
        int price,
        bool isForbidden,
        bool isEquipped,
        bool hasModifyData) =>
        Check(itemId, itemTypeBits, count, price, isForbidden, isEquipped, hasModifyData) == null;
}

internal interface ILiveStashBag
{
    bool IsRoamingReady { get; }
    IReadOnlyDictionary<int, int> ReadEligiblePersonalItems();
    bool CanDeposit(int itemId, int quantity, out string reason);
    bool CanWithdraw(int itemId, int quantity, out string reason);
    bool TryDebitPersonal(int itemId, int quantity, out string reason);
    bool TryCreditPersonal(int itemId, int quantity, out string reason);
    string GetItemName(int itemId);
}

internal sealed record LiveStashItemSnapshot(int ItemId, int PersonalCount, int SharedAvailable, string Name);

internal sealed class LiveStashLedger : IDisposable
{
    internal const int MaxQuantityPerTransfer = 99;
    internal const int MaxStackPerItem = 999999;
    internal const int MaxDistinctItems = 128;
    private const int MaxRecordedTransferIds = 512;

    private sealed class DiskImage
    {
        public long Revision { get; set; }
        public Dictionary<int, int> Items { get; set; } = new();
        public List<Guid> AppliedDeposits { get; set; } = new();
        public List<WithdrawRecord> AppliedWithdraws { get; set; } = new();
    }

    internal sealed record WithdrawRecord(Guid TransferId, int ItemId, int Quantity);

    private readonly FileStream lease;
    private readonly byte[] key;
    private readonly string path;
    private readonly SortedDictionary<int, int> items = new();
    private readonly List<Guid> appliedDeposits = new();
    private readonly HashSet<Guid> appliedDepositSet = new();
    private readonly List<WithdrawRecord> appliedWithdraws = new();
    private readonly Dictionary<Guid, WithdrawRecord> appliedWithdrawMap = new();

    internal long Revision { get; private set; } = 1;
    internal IReadOnlyDictionary<int, int> Items => items;

    internal LiveStashLedger(string storageRoot, Guid campaign, string token)
    {
        if (campaign == Guid.Empty || string.IsNullOrEmpty(token) || token.Length != 32 || !token.All(Uri.IsHexDigit) ||
            string.IsNullOrEmpty(storageRoot) || !Path.IsPathFullyQualified(storageRoot))
            throw new ArgumentException("Invalid live stash identity");

        string dir = Path.Combine(storageRoot, "coop-live-stash-v1");
        Directory.CreateDirectory(dir);
        string name = campaign.ToString("N");
        string guard = Path.Combine(dir, name + ".lock");
        path = Path.Combine(dir, name + ".bin");
        key = HMACSHA256.HashData(Convert.FromHexString(token),
            Encoding.UTF8.GetBytes("HAST/live-v1/book/" + name + "/" + Path.GetFullPath(dir).ToUpperInvariant()));
        lease = new FileStream(guard, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (File.Exists(path))
                LoadFromDisk();
            else
                SaveToDisk();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal int CountOf(int itemId) => items.TryGetValue(itemId, out int c) ? c : 0;

    internal bool TryApplyDeposit(Guid transferId, int itemId, int quantity, out string error)
    {
        error = null;
        if (transferId == Guid.Empty || itemId <= 0 || quantity < 1 || quantity > MaxQuantityPerTransfer)
        {
            error = "invalid-deposit-request";
            return false;
        }
        if (appliedDepositSet.Contains(transferId))
            return true; // Idempotent replay: already credited once.

        items.TryGetValue(itemId, out int cur);
        if (cur == 0 && items.Count >= MaxDistinctItems)
        {
            error = "stash-item-limit-reached";
            return false;
        }
        if ((long)cur + quantity > MaxStackPerItem)
        {
            error = "stash-stack-full";
            return false;
        }

        items[itemId] = cur + quantity;
        Revision = checked(Revision + 1);
        RecordDepositId(transferId);
        SaveToDisk();
        return true;
    }

    internal bool TryApplyWithdraw(Guid transferId, int itemId, int quantity, out bool alreadyProcessed, out string error)
    {
        alreadyProcessed = false;
        error = null;
        if (transferId == Guid.Empty || itemId <= 0 || quantity < 1 || quantity > MaxQuantityPerTransfer)
        {
            error = "invalid-withdraw-request";
            return false;
        }
        if (appliedWithdrawMap.TryGetValue(transferId, out var existing))
        {
            if (existing.ItemId == itemId && existing.Quantity == quantity)
            {
                alreadyProcessed = true;
                return true;
            }
            error = "transfer-id-conflict";
            return false;
        }

        if (!items.TryGetValue(itemId, out int cur) || cur < quantity)
        {
            error = "insufficient-stash-stock";
            return false;
        }

        int next = cur - quantity;
        if (next == 0) items.Remove(itemId);
        else items[itemId] = next;

        Revision = checked(Revision + 1);
        RecordWithdraw(new WithdrawRecord(transferId, itemId, quantity));
        SaveToDisk();
        return true;
    }

    internal void CompensateFailedLocalWithdraw(int itemId, int quantity)
    {
        if (itemId <= 0 || quantity <= 0) return;
        items.TryGetValue(itemId, out int cur);
        items[itemId] = cur + quantity;
        Revision = checked(Revision + 1);
        SaveToDisk();
    }

    internal string EncodeSnapshot()
    {
        var sb = new StringBuilder(64);
        sb.Append("S|").Append(Revision.ToString(CultureInfo.InvariantCulture)).Append('|');
        bool first = true;
        foreach (var kv in items)
        {
            if (kv.Value <= 0) continue;
            string entry = FormattableString.Invariant($"{kv.Key}:{kv.Value}");
            if (sb.Length + entry.Length + 1 > 1600) break;
            if (!first) sb.Append(',');
            sb.Append(entry);
            first = false;
        }
        return sb.ToString();
    }

    internal static bool TryParseSnapshot(string text, out long revision, out SortedDictionary<int, int> parsed)
    {
        revision = 0;
        parsed = null;
        if (string.IsNullOrEmpty(text)) return false;
        var parts = text.Split('|');
        if (parts.Length != 3 || parts[0] != "S" ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out revision) || revision < 1)
            return false;
        var map = new SortedDictionary<int, int>();
        if (parts[2].Length > 0)
        {
            foreach (var token in parts[2].Split(','))
            {
                var kv = token.Split(':');
                if (kv.Length != 2 ||
                    !int.TryParse(kv[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                    !int.TryParse(kv[1], NumberStyles.None, CultureInfo.InvariantCulture, out int qty) || qty <= 0)
                    return false;
                map[id] = qty;
            }
        }
        parsed = map;
        return true;
    }

    private void RecordDepositId(Guid id)
    {
        appliedDeposits.Add(id);
        appliedDepositSet.Add(id);
        while (appliedDeposits.Count > MaxRecordedTransferIds)
        {
            appliedDepositSet.Remove(appliedDeposits[0]);
            appliedDeposits.RemoveAt(0);
        }
    }

    private void RecordWithdraw(WithdrawRecord rec)
    {
        appliedWithdraws.Add(rec);
        appliedWithdrawMap[rec.TransferId] = rec;
        while (appliedWithdraws.Count > MaxRecordedTransferIds)
        {
            appliedWithdrawMap.Remove(appliedWithdraws[0].TransferId);
            appliedWithdraws.RemoveAt(0);
        }
    }

    private void LoadFromDisk()
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length <= 32) throw new IOException("Corrupt live stash ledger");
        byte[] tag = bytes[..32];
        byte[] body = bytes[32..];
        if (!CryptographicOperations.FixedTimeEquals(tag, HMACSHA256.HashData(key, body)))
            throw new IOException("Live stash ledger HMAC mismatch");
        var img = JsonSerializer.Deserialize<DiskImage>(body) ?? throw new InvalidDataException("Empty live stash ledger");
        if (img.Revision < 1) throw new InvalidDataException("Invalid live stash revision");
        Revision = img.Revision;
        items.Clear();
        if (img.Items != null)
            foreach (var kv in img.Items)
                if (kv.Key > 0 && kv.Value > 0) items[kv.Key] = kv.Value;
        appliedDeposits.Clear();
        appliedDepositSet.Clear();
        if (img.AppliedDeposits != null)
            foreach (var g in img.AppliedDeposits)
                if (g != Guid.Empty && appliedDepositSet.Add(g)) appliedDeposits.Add(g);
        appliedWithdraws.Clear();
        appliedWithdrawMap.Clear();
        if (img.AppliedWithdraws != null)
            foreach (var w in img.AppliedWithdraws)
                if (w != null && w.TransferId != Guid.Empty && !appliedWithdrawMap.ContainsKey(w.TransferId))
                {
                    appliedWithdraws.Add(w);
                    appliedWithdrawMap[w.TransferId] = w;
                }
    }

    private void SaveToDisk()
    {
        var img = new DiskImage
        {
            Revision = Revision,
            Items = new Dictionary<int, int>(items),
            AppliedDeposits = new List<Guid>(appliedDeposits),
            AppliedWithdraws = new List<WithdrawRecord>(appliedWithdraws)
        };
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(img);
        byte[] tag = HMACSHA256.HashData(key, body);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(tag);
            fs.Write(body);
            fs.Flush(true);
        }
        File.Move(tmp, path, true);
    }

    public void Dispose()
    {
        lease?.Dispose();
        CryptographicOperations.ZeroMemory(key);
    }
}

// Live zero-relog multi-item shared stash controller running over WithdrawalWire.
// Preserves strict single-owner custody and atomic debit-before-credit invariants.
internal sealed class LiveStashRuntime : IDisposable
{
    private readonly bool host;
    private readonly Guid campaign;
    private readonly LiveStashLedger ledger;
    private readonly WithdrawalWire wire;
    private readonly ILiveStashBag bag;

    private SortedDictionary<int, int> peerItems = new();
    private long peerRevision;
    private string fault, notice;
    private string lastReply;
    private Guid lastReplyTransferId;

    // Join in-flight request state
    private Guid pendingId;
    private bool pendingDeposit;
    private int pendingItemId;
    private int pendingQuantity;
    private string pendingWirePayload;
    private readonly HashSet<Guid> creditedWithdraws = new();

    internal Action<string> Trace { get; set; }
    internal Guid Campaign => campaign;
    internal bool IsHost => host;
    internal bool Connected => wire.Ready;
    internal bool Ready => fault == null && (host || (wire.Ready && peerRevision > 0));
    internal bool Pending => !host && pendingId != Guid.Empty;
    internal long Revision => host ? ledger.Revision : peerRevision;
    internal string Status => fault != null ? "Held" : !Ready ? "Synchronizing..." : "Live Sync";
    internal string StatusDetail => fault != null ? "Stash held: " + fault :
        Pending ? $"{(pendingDeposit ? "Depositing" : "Withdrawing")} item {pendingItemId} x{pendingQuantity}..." :
        notice ?? (Connected ? "Connected — live zero-relog sync" : (host ? "Host ready (waiting for partner)" : "Waiting for Host"));

    internal LiveStashRuntime(
        bool host,
        string ipv4,
        int port,
        Guid campaign,
        string token,
        string storageRoot,
        ILiveStashBag bag,
        CoopNetworkSettings net = null)
    {
        this.host = host;
        this.campaign = campaign;
        this.bag = bag ?? throw new ArgumentNullException(nameof(bag));
        if (host)
            ledger = new LiveStashLedger(storageRoot, campaign, token);
        bool lan = net?.AllowNonLoopback == true;
        string bindIp = lan ? net.BindAddress : null;
        string targetIp = lan ? net.HostAddress : ipv4;
        bool? listenMode = lan ? host : null;
        string secret = lan ? net.SharedSecret : null;
        try
        {
            var derived = HMACSHA256.HashData(Convert.FromHexString(token),
                Encoding.ASCII.GetBytes("Hero/live-stash/v1/" + campaign.ToString("N")));
            try
            {
                wire = new WithdrawalWire(host, targetIp, port, Convert.ToHexString(derived.AsSpan(0, 16)), campaign, lan, bindIp, listenMode, secret);
            }
            finally { CryptographicOperations.ZeroMemory(derived); }
        }
        catch
        {
            ledger?.Dispose();
            throw;
        }
    }

    internal IReadOnlyDictionary<int, int> SharedItems => host ? ledger.Items : peerItems;

    internal int SharedCountOf(int itemId)
    {
        var map = SharedItems;
        return map.TryGetValue(itemId, out int c) ? c : 0;
    }

    internal List<LiveStashItemSnapshot> BuildRows()
    {
        var personal = bag.IsRoamingReady ? bag.ReadEligiblePersonalItems() : new Dictionary<int, int>();
        var shared = SharedItems;
        var allIds = new SortedSet<int>();
        foreach (var kv in shared) if (kv.Value > 0) allIds.Add(kv.Key);
        foreach (var kv in personal) if (kv.Value > 0) allIds.Add(kv.Key);

        var rows = new List<LiveStashItemSnapshot>(allIds.Count);
        foreach (int id in allIds)
        {
            personal.TryGetValue(id, out int pCount);
            shared.TryGetValue(id, out int sCount);
            if (pCount <= 0 && sCount <= 0) continue;
            string name = bag.GetItemName(id);
            if (string.IsNullOrWhiteSpace(name)) name = "Item #" + id;
            rows.Add(new LiveStashItemSnapshot(id, pCount, sCount, name));
        }
        // Show items currently in the shared stash first, then personal items by ItemId.
        rows.Sort((a, b) =>
        {
            bool aShared = a.SharedAvailable > 0;
            bool bShared = b.SharedAvailable > 0;
            if (aShared != bShared) return aShared ? -1 : 1;
            return a.ItemId.CompareTo(b.ItemId);
        });
        return rows;
    }

    internal void RequestRefresh()
    {
        if (fault != null || !wire.Ready) return;
        if (host)
            PublishHostSnapshot();
        else if (pendingId == Guid.Empty)
            wire.Set(WithdrawalVerb.Request, campaign, "P");
    }

    internal bool RequestTransfer(int itemId, bool deposit, int quantity, out string message)
    {
        message = null;
        if (fault != null) { message = "Stash held: " + fault; notice = message; return false; }
        if (!Ready) { message = "Waiting for live stash sync"; notice = message; return false; }
        if (Pending) { message = "Finish pending transfer first"; notice = message; return false; }
        if (!bag.IsRoamingReady) { message = "Enter roaming mode to transfer"; notice = message; return false; }
        if (itemId <= 0 || quantity < 1 || quantity > LiveStashLedger.MaxQuantityPerTransfer)
        {
            message = "Invalid item or quantity";
            notice = message;
            return false;
        }

        if (deposit)
        {
            if (!bag.CanDeposit(itemId, quantity, out var why))
            {
                message = why ?? "Item cannot be deposited";
                notice = message;
                return false;
            }
        }
        else
        {
            if (SharedCountOf(itemId) < quantity)
            {
                message = "Insufficient quantity in shared stash";
                notice = message;
                return false;
            }
            if (!bag.CanWithdraw(itemId, quantity, out var why))
            {
                message = why ?? "Insufficient bag space";
                notice = message;
                return false;
            }
        }

        var transferId = Guid.NewGuid();
        if (host)
            return ExecuteHostLocalTransfer(transferId, itemId, deposit, quantity, out message);

        // Join:
        if (deposit)
        {
            // Atomic debit-before-credit: remove from Join's bag FIRST before sending deposit to Host.
            if (!bag.TryDebitPersonal(itemId, quantity, out var debitErr))
            {
                message = debitErr ?? "Failed to remove item from bag";
                notice = message;
                return false;
            }
            pendingId = transferId;
            pendingDeposit = true;
            pendingItemId = itemId;
            pendingQuantity = quantity;
            pendingWirePayload = FormattableString.Invariant($"D|{itemId}|{quantity}|{Revision}");
            notice = null;
            if (wire.Ready) wire.Set(WithdrawalVerb.Request, pendingId, pendingWirePayload);
            Trace?.Invoke($"STASH LIVE JOIN-DEPOSIT-SENT id={transferId:N} item={itemId} qty={quantity} rev={Revision}");
            message = "Deposit sent";
            return true;
        }
        else
        {
            // Withdraw: send request to Host; Host debits ledger FIRST and replies OK before Join credits bag.
            pendingId = transferId;
            pendingDeposit = false;
            pendingItemId = itemId;
            pendingQuantity = quantity;
            pendingWirePayload = FormattableString.Invariant($"W|{itemId}|{quantity}|{Revision}");
            notice = null;
            if (wire.Ready) wire.Set(WithdrawalVerb.Request, pendingId, pendingWirePayload);
            Trace?.Invoke($"STASH LIVE JOIN-WITHDRAW-SENT id={transferId:N} item={itemId} qty={quantity} rev={Revision}");
            message = "Withdraw requested";
            return true;
        }
    }

    private bool ExecuteHostLocalTransfer(Guid transferId, int itemId, bool deposit, int quantity, out string message)
    {
        if (deposit)
        {
            // Atomic debit-before-credit: debit Host bag FIRST, then credit ledger.
            if (!bag.TryDebitPersonal(itemId, quantity, out var debitErr))
            {
                message = debitErr ?? "Failed to remove item from bag";
                notice = message;
                return false;
            }
            if (!ledger.TryApplyDeposit(transferId, itemId, quantity, out var ledgerErr))
            {
                bag.TryCreditPersonal(itemId, quantity, out _);
                message = ledgerErr ?? "Deposit refused";
                notice = message;
                return false;
            }
            notice = $"Deposited x{quantity}";
            message = notice;
            Trace?.Invoke($"STASH LIVE HOST-DEPOSIT id={transferId:N} item={itemId} qty={quantity} rev={ledger.Revision}");
            if (wire.Ready) PublishHostSnapshot();
            return true;
        }
        else
        {
            // Atomic debit-before-credit: debit Host ledger FIRST, then credit Host bag.
            if (!ledger.TryApplyWithdraw(transferId, itemId, quantity, out _, out var ledgerErr))
            {
                message = ledgerErr ?? "Insufficient stash stock";
                notice = message;
                return false;
            }
            if (!bag.TryCreditPersonal(itemId, quantity, out var creditErr))
            {
                ledger.CompensateFailedLocalWithdraw(itemId, quantity);
                message = creditErr ?? "Failed to add item to bag";
                notice = message;
                return false;
            }
            notice = $"Withdrew x{quantity}";
            message = notice;
            Trace?.Invoke($"STASH LIVE HOST-WITHDRAW id={transferId:N} item={itemId} qty={quantity} rev={ledger.Revision}");
            if (wire.Ready) PublishHostSnapshot();
            return true;
        }
    }

    internal void Tick()
    {
        if (fault != null) return;
        try
        {
            wire.Tick(campaign);
            if (!wire.Ready)
            {
                if (!host) peerRevision = 0;
                return;
            }

            if (host)
            {
                while (wire.TryRead(out var msg))
                    HandleHostIncoming(msg);
                PublishHostSnapshot();
            }
            else
            {
                while (wire.TryRead(out var msg))
                    HandleJoinIncoming(msg);
                if (pendingId != Guid.Empty && !string.IsNullOrEmpty(pendingWirePayload))
                    wire.Set(WithdrawalVerb.Request, pendingId, pendingWirePayload);
            }
        }
        catch (Exception e)
        {
            fault = e.GetBaseException().Message;
            wire.Clear();
            Trace?.Invoke("STASH LIVE HOLD " + fault);
        }
    }

    private void PublishHostSnapshot()
    {
        if (!wire.Ready) return;
        string snap = ledger.EncodeSnapshot();
        string payload = string.IsNullOrEmpty(lastReply) ? snap : snap + ";" + lastReply;
        Guid receipt = lastReplyTransferId != Guid.Empty ? lastReplyTransferId : campaign;
        wire.Set(WithdrawalVerb.Permit, receipt, payload);
    }

    private void HandleHostIncoming(WithdrawalMessage msg)
    {
        if (msg.Verb != WithdrawalVerb.Request || string.IsNullOrEmpty(msg.Payload)) return;
        if (msg.Payload == "P")
        {
            PublishHostSnapshot();
            return;
        }
        var p = msg.Payload.Split('|');
        if (p.Length != 4 || (p[0] != "D" && p[0] != "W") ||
            !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int itemId) || itemId <= 0 ||
            !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out int qty) || qty < 1 || qty > LiveStashLedger.MaxQuantityPerTransfer)
            return;

        if (p[0] == "D")
        {
            if (ledger.TryApplyDeposit(msg.Receipt, itemId, qty, out var err))
            {
                lastReplyTransferId = msg.Receipt;
                lastReply = FormattableString.Invariant($"A|{msg.Receipt:N}|OK|D|{itemId}|{qty}");
                Trace?.Invoke($"STASH LIVE HOST-ACCEPT-JOIN-DEPOSIT id={msg.Receipt:N} item={itemId} qty={qty} rev={ledger.Revision}");
            }
            else
            {
                lastReplyTransferId = msg.Receipt;
                lastReply = FormattableString.Invariant($"A|{msg.Receipt:N}|ERR|{err ?? "refused"}");
            }
        }
        else
        {
            if (ledger.TryApplyWithdraw(msg.Receipt, itemId, qty, out bool replay, out var err))
            {
                lastReplyTransferId = msg.Receipt;
                lastReply = FormattableString.Invariant($"A|{msg.Receipt:N}|OK|W|{itemId}|{qty}");
                if (!replay)
                    Trace?.Invoke($"STASH LIVE HOST-ACCEPT-JOIN-WITHDRAW id={msg.Receipt:N} item={itemId} qty={qty} rev={ledger.Revision}");
            }
            else
            {
                lastReplyTransferId = msg.Receipt;
                lastReply = FormattableString.Invariant($"A|{msg.Receipt:N}|ERR|{err ?? "refused"}");
            }
        }
        PublishHostSnapshot();
    }

    private void HandleJoinIncoming(WithdrawalMessage msg)
    {
        if (msg.Verb != WithdrawalVerb.Permit || string.IsNullOrEmpty(msg.Payload)) return;
        int sep = msg.Payload.IndexOf(';');
        string snapPart = sep >= 0 ? msg.Payload[..sep] : msg.Payload;
        string ackPart = sep >= 0 && sep + 1 < msg.Payload.Length ? msg.Payload[(sep + 1)..] : null;

        if (LiveStashLedger.TryParseSnapshot(snapPart, out long rev, out var map) && rev >= peerRevision)
        {
            peerRevision = rev;
            peerItems = map;
        }

        if (pendingId == Guid.Empty || string.IsNullOrEmpty(ackPart)) return;
        var a = ackPart.Split('|');
        if (a.Length < 3 || a[0] != "A" || !Guid.TryParseExact(a[1], "N", out var ackId) || ackId != pendingId)
            return;

        if (a[2] == "OK" && a.Length == 6 &&
            int.TryParse(a[4], NumberStyles.None, CultureInfo.InvariantCulture, out int itemId) &&
            int.TryParse(a[5], NumberStyles.None, CultureInfo.InvariantCulture, out int qty))
        {
            if (a[3] == "W" && !pendingDeposit && itemId == pendingItemId && qty == pendingQuantity)
            {
                if (creditedWithdraws.Add(pendingId))
                {
                    if (bag.TryCreditPersonal(itemId, qty, out var creditErr))
                    {
                        notice = $"Withdrew x{qty}";
                        Trace?.Invoke($"STASH LIVE JOIN-WITHDRAW-CREDITED id={pendingId:N} item={itemId} qty={qty} rev={peerRevision}");
                    }
                    else
                    {
                        notice = "Credit failed: " + (creditErr ?? "bag full");
                    }
                }
            }
            else if (a[3] == "D" && pendingDeposit)
            {
                notice = $"Deposited x{qty}";
                Trace?.Invoke($"STASH LIVE JOIN-DEPOSIT-CONFIRMED id={pendingId:N} item={itemId} qty={qty} rev={peerRevision}");
            }
            ClearPending();
        }
        else if (a[2] == "ERR")
        {
            string reason = a.Length >= 4 ? a[3] : "refused";
            if (pendingDeposit)
            {
                // Host rejected deposit: refund Join's debited item so zero items are lost.
                bag.TryCreditPersonal(pendingItemId, pendingQuantity, out _);
            }
            notice = "Transfer refused: " + reason;
            ClearPending();
        }
    }

    private void ClearPending()
    {
        pendingId = Guid.Empty;
        pendingDeposit = false;
        pendingItemId = 0;
        pendingQuantity = 0;
        pendingWirePayload = null;
        wire.Clear();
    }

    public void Dispose()
    {
        wire?.Dispose();
        ledger?.Dispose();
    }
}
