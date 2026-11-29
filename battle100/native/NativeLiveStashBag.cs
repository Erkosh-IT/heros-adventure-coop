using System;
using System.Collections.Generic;
using HerosAdventureCoop.Stash;
using WuLin;

namespace HerosAdventureCoop;

// Native IL2CPP inventory adapter for LiveStashRuntime.
// Works on ANY roaming map and ANY save slot (no Save0 or fixed-map lock),
// strictly enforcing StashItemPolicy (fail-closed against quest/story/key/plot/equipped/forged items).
internal sealed class NativeLiveStashBag : ILiveStashBag
{
    private readonly int mainThread;
    private readonly Dictionary<int, string> nameCache = new();

    internal NativeLiveStashBag()
    {
        mainThread = Environment.CurrentManagedThreadId;
    }

    public bool IsRoamingReady
    {
        get
        {
            try
            {
                if (!MapManager.HasInstance) return false;
                int curMap = MapManager.Instance.GetCurMapID();
                bool isWorldMap = curMap > 0 && MapManager.Instance.IsWorldMapID(curMap);
                return Environment.CurrentManagedThreadId == mainThread &&
                    RoamingManager.HasInstance &&
                    CoopMapPolicy.IsLiveStashAllowed(curMap, isWorldMap, RoamingManager.IsRoamingMode, GameManager.IsLoadingMap) &&
                    RoamingManager.PlayerIsControlable && !RoamingManager.IsInStory &&
                    !RoamingManager.PrepareToBattle &&
                    PlayerTeamManager.HasInstance && PlayerTeamManager.Instance.TeamInventory != null &&
                    SaveManager.HasInstance && !SaveManager.Instance.IsSavingOrLoading &&
                    !SaveManager.Instance.isAskingBackup;
            }
            catch { return false; }
        }
    }

    private static string CheckRowEligibility(GameItemInstance row, int count)
    {
        if (row == null || !row.IsValid) return "invalid-item";
        var data = row.Templete;
        if (data == null) return "missing-template";
        return StashItemPolicy.Check(
            row.TempleteId,
            (long)data.Type,
            count,
            data.Price,
            row.IsForbidden,
            row.cachedEquipingCharacter != null,
            row.modifyData != null);
    }

    private static string CheckTemplateEligibility(int itemId, int quantity)
    {
        var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(itemId);
        if (data == null) return "unknown-item-template";
        return StashItemPolicy.Check(
            itemId,
            (long)data.Type,
            quantity,
            data.Price,
            isForbidden: false,
            isEquipped: false,
            hasModifyData: false);
    }

    public IReadOnlyDictionary<int, int> ReadEligiblePersonalItems()
    {
        var result = new Dictionary<int, int>();
        if (!IsRoamingReady) return result;
        try
        {
            var pack = PlayerTeamManager.Instance.TeamInventory;
            var contents = pack?.Contents;
            if (contents == null || contents.Count > 4096) return result;
            for (int i = 0; i < contents.Count; i++)
            {
                var row = contents[i];
                if (row == null || !row.IsValid || row.Stack <= 0) continue;
                if (CheckRowEligibility(row, row.Stack) != null) continue;
                int id = row.TempleteId;
                result[id] = result.TryGetValue(id, out int cur) ? cur + row.Stack : row.Stack;
                if (!nameCache.ContainsKey(id))
                {
                    try
                    {
                        string n = row.ItemName;
                        if (!string.IsNullOrWhiteSpace(n)) nameCache[id] = n;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return result;
    }

    public bool CanDeposit(int itemId, int quantity, out string reason)
    {
        reason = null;
        if (!IsRoamingReady) { reason = "Enter roaming mode to deposit"; return false; }
        if (quantity < 1 || quantity > LiveStashLedger.MaxQuantityPerTransfer) { reason = "Invalid quantity"; return false; }
        var tmplReason = CheckTemplateEligibility(itemId, quantity);
        if (tmplReason != null) { reason = "Blocked by stash policy: " + tmplReason; return false; }
        var eligible = ReadEligiblePersonalItems();
        if (!eligible.TryGetValue(itemId, out int available) || available < quantity)
        {
            reason = "Insufficient eligible items in bag";
            return false;
        }
        return true;
    }

    public bool CanWithdraw(int itemId, int quantity, out string reason)
    {
        reason = null;
        if (!IsRoamingReady) { reason = "Enter roaming mode to withdraw"; return false; }
        if (quantity < 1 || quantity > LiveStashLedger.MaxQuantityPerTransfer) { reason = "Invalid quantity"; return false; }
        var tmplReason = CheckTemplateEligibility(itemId, quantity);
        if (tmplReason != null) { reason = "Blocked by stash policy: " + tmplReason; return false; }
        try
        {
            var pack = PlayerTeamManager.Instance.TeamInventory;
            var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(itemId);
            if (data == null || pack == null) { reason = "Inventory unavailable"; return false; }
            if (pack.Capacity > 0 && !pack.HasSpace(data, quantity))
            {
                reason = "Insufficient bag space";
                return false;
            }
        }
        catch (Exception e)
        {
            reason = e.GetBaseException().Message;
            return false;
        }
        return true;
    }

    public bool TryDebitPersonal(int itemId, int quantity, out string reason)
    {
        if (!CanDeposit(itemId, quantity, out reason)) return false;
        try
        {
            var team = PlayerTeamManager.Instance;
            var pack = team.TeamInventory;
            int before = pack.GetItemCountById(itemId);
            if (before < quantity) { reason = "Insufficient item count"; return false; }
            bool removed = team.RemoveItem(itemId, quantity, false);
            int after = pack.GetItemCountById(itemId);
            if (!removed || after != before - quantity)
            {
                reason = "Native inventory removal mismatch";
                return false;
            }
            return true;
        }
        catch (Exception e)
        {
            reason = e.GetBaseException().Message;
            return false;
        }
    }

    public bool TryCreditPersonal(int itemId, int quantity, out string reason)
    {
        reason = null;
        if (!IsRoamingReady) { reason = "Not in roaming mode"; return false; }
        try
        {
            var pack = PlayerTeamManager.Instance.TeamInventory;
            var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>()?.GetData(itemId);
            if (data == null || pack == null) { reason = "Item template or bag unavailable"; return false; }
            bool needCheck = pack.Capacity > 0;
            bool added = pack.AddItem(data, quantity, needCheck);
            if (!added)
            {
                reason = "Native inventory add failed";
                return false;
            }
            return true;
        }
        catch (Exception e)
        {
            reason = e.GetBaseException().Message;
            return false;
        }
    }

    public string GetItemName(int itemId)
    {
        if (nameCache.TryGetValue(itemId, out var cached)) return cached;
        try
        {
            var detached = new GameItemInstance(itemId, 1, -1);
            if (detached.IsValid && detached.TempleteId == itemId && !string.IsNullOrWhiteSpace(detached.ItemName))
            {
                nameCache[itemId] = detached.ItemName;
                return detached.ItemName;
            }
        }
        catch { }
        return "Item #" + itemId;
    }
}
