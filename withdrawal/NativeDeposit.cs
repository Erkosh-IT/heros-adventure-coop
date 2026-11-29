using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Stash;
using UnityEngine;
using WuLin;

namespace HerosAdventureCoop;

internal static class NativeDeposit
{
    private const int Pill = 23204;
    private const string Account = "76561197960287930";
    private static readonly Guid Process = ProcessIdentity();
    private static ManualLogSource log;
    private static StashLedger ledger;
    private static Harmony hooks;
    private static Application.LogCallback errors;
    private static int mainThread, watchErrors, observedError;
    private static string directory, slotName, originalBag;
    private static SlotContent opening, loaded;
    private static bool selected, reading, readFailed, verifying, saveStarted, saveReturned;
    private static long nextProbe;
    private static long saveDeadline;
    private static bool iteratorDone;
    private static int map;
    private static IntPtr decodedParty, decodedPack;
    private static int decodedCount, partyReads;
    private static bool recipient;
    private static SlotContent terminalBefore, terminalCompleted;
    private static bool terminalReturned, terminalIteratorDone;
    private static long terminalDeadline;
    private static string withdrawalBag;
    internal static Guid ProcessId => Process;
    internal static string LoadedSlot => loaded?.Digest;
    internal static string WithdrawalBagHash => withdrawalBag;

    private static Guid ProcessIdentity()
    {
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(current.Id);
        writer.Write(current.StartTime.ToUniversalTime().Ticks);
        return new Guid(SHA256.HashData(bytes.ToArray()).AsSpan(0, 16));
    }

    internal static bool VerifiedCommittedLoad =>
        ledger?.Receipt is { Phase: DepositPhase.Committed } receipt && loaded != null &&
        loaded.Digest == receipt.SavedSlot && originalBag == receipt.AfterBag && !reading && !verifying;

    // A finalized one-shot campaign can only publish its immutable empty projection.
    // On a later manual generation, the verified active party must still have the
    // exact funded Host bag. No new payment or write can use this read-only evidence.
    internal static bool VerifiedTerminalReadOnly =>
        ledger?.Receipt is { Phase: DepositPhase.Committed } receipt &&
        ledger.Withdrawal?.Phase == WithdrawalPhase.Finalized &&
        ledger.Available == 0 && ledger.Reserved == 0 && ledger.Finalized == 1 &&
        ledger.Snapshot.Revision == 4 && ledger.Snapshot.Items.Count == 0 &&
        receipt.OriginProcess != Process && !reading && !verifying && terminalBefore==null &&
        (terminalCompleted!=null || (loaded != null && loaded.Digest != receipt.BeforeSlot &&
        decodedCount == 1 && decodedParty != IntPtr.Zero && decodedPack != IntPtr.Zero &&
        originalBag == receipt.AfterBag));

    internal static void Install(ManualLogSource logger, StashLedger hostLedger, bool join = false)
    {
        if ((hostLedger == null) != join || hooks != null) throw new InvalidOperationException("Invalid role or existing save observer");
        recipient = join;
        string role = join ? "Join" : "Host";
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string isolation = Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT");
        using var game = System.Diagnostics.Process.GetCurrentProcess();
        if (!string.Equals(profile, @"C:\Users\Hero" + role, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(profile, isolation, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(game.MainModule.FileName, $@"C:\HeroDual\{role}\Wulin.exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Paths.BepInExRootPath, $@"C:\HeroDual\{role}\BepInEx", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFullPath(Application.persistentDataPath),
                Path.Combine(profile, "AppData", "LocalLow", "DefaultCompany", "Wulin"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Expected isolated Host test profile");
        directory = Path.Combine(Application.persistentDataPath, Account, "Save0");
        log = logger;
        ledger = hostLedger;
        mainThread = Environment.CurrentManagedThreadId;
        try
        {
            hooks = new Harmony("local.herosadventure.coop.deposit.save0");
            Patch("Load", new[] { typeof(SaveManager.SaveDataInfo) }, nameof(Select), null);
            Patch("Load", Type.EmptyTypes, nameof(BeginRead), nameof(EndRead));
            Patch("ReportSaveFileErrorWhileLoading", new[] { typeof(string) }, nameof(ReadError), null);
            var teamLoad = AccessTools.DeclaredMethod(typeof(SaveObjectPlayerTeam), "LoadInto", new[] { typeof(SaveObjectBase) })
                ?? throw new MissingMethodException("SaveObjectPlayerTeam.LoadInto");
            hooks.Patch(teamLoad, prefix: new HarmonyMethod(typeof(NativeDeposit), nameof(BeginParty)),
                postfix: new HarmonyMethod(typeof(NativeDeposit), nameof(EndParty)));
            Patch("Save", new[] { typeof(bool) }, nameof(BeginWrite), nameof(EndWrite));
            var coroutine = typeof(SaveManager).GetNestedType("_SaveAsync_d__64", BindingFlags.Public | BindingFlags.NonPublic);
            var step = AccessTools.DeclaredMethod(coroutine, "MoveNext", Type.EmptyTypes) ?? throw new MissingMethodException("SaveAsync.MoveNext");
            hooks.Patch(step, postfix: new HarmonyMethod(typeof(NativeDeposit), nameof(SaveStep)));
            errors = (Action<string, string, LogType>)OnLog;
            Application.add_logMessageReceivedThreaded(errors);
            log.LogInfo($"DEPOSIT READY process={Process:N} phase={ledger?.Receipt?.Phase.ToString() ?? "None"} role={role}");
        }
        catch { Stop(); throw; }
    }

    private static void Patch(string name, Type[] args, string prefix, string postfix)
    {
        var method = AccessTools.DeclaredMethod(typeof(SaveManager), name, args) ?? throw new MissingMethodException(name);
        hooks.Patch(method, prefix: new HarmonyMethod(typeof(NativeDeposit), prefix),
            postfix: postfix == null ? null : new HarmonyMethod(typeof(NativeDeposit), postfix));
    }

    private static bool ActivePath(string path)
    {
        string value = path?.Replace('\\', '/').TrimEnd('/');
        return value?.TrimStart('/') == Account + "/Save0" ||
            string.Equals(value, directory.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private static void Select(SaveManager __instance, SaveManager.SaveDataInfo __0)
    {
        ClearTerminalSave();
        if (verifying) Hold("Another load started during the deposit save");
        originalBag = withdrawalBag = null;
        loaded = opening = null;
        readFailed = reading = selected = false;
        try
        {
            if (__0 == null || !__0.isValid || __0.saveIndex != 0 || __instance.IsSavingOrLoading)
            { log.LogWarning("DEPOSIT load selection is invalid, busy or outside Save0"); return; }
            selected = ActivePath(__0.FullPath) || __0.FullPath?.TrimStart('/', '\\') == "Save0";
            slotName = __0.overrideName;
            map = __0.mapId;
            log.LogInfo($"DEPOSIT SELECT manual={selected} map={map} path={__0.FullPath}");
        }
        catch (Exception e) { selected = false; log.LogWarning("DEPOSIT ineligible load " + e.Message); }
    }

    private static void BeginRead()
    {
        ClearTerminalSave();
        if (verifying) Hold("Another load started during the deposit save");
        loaded = opening = null;
        originalBag = withdrawalBag = null;
        if (reading) readFailed = true;
        reading = selected && !readFailed;
        selected = false;
        decodedParty = decodedPack = IntPtr.Zero;
        partyReads = 0;
        if (!reading) { log.LogWarning("DEPOSIT no matching Save0 selection"); return; }
        try
        {
            if (!ActivePath(SaveManager.SavePath)) throw new IOException("Wrong load path");
            opening = SlotContent.Read(directory);
            Volatile.Write(ref observedError, 0);
        }
        catch (Exception e) { readFailed = true; log.LogWarning("DEPOSIT load held " + e.Message); }
    }

    private static void ReadError(string __0)
    {
        if (reading) { readFailed = true; log.LogWarning("DEPOSIT native load error " + __0); }
    }

    private static void BeginParty()
    {
        if (!reading) return;
        partyReads++;
        Volatile.Write(ref watchErrors, 1);
    }

    private static void EndParty(SaveObjectPlayerTeam __instance)
    {
        if (!reading) return;
        Volatile.Write(ref watchErrors, 0);
        try
        {
            var pack = __instance.playerTeamInventory ?? throw new InvalidDataException("No decoded party inventory");
            decodedParty = __instance.Pointer;
            decodedPack = pack.Pointer;
            decodedCount = pack.GetItemCountById(Pill);
            log.LogInfo($"DEPOSIT PARTY-READ count={decodedCount} calls={partyReads}");
        }
        catch (Exception e) { readFailed = true; log.LogWarning("DEPOSIT party load held " + e.Message); }
    }

    private static void EndRead(SaveManager __instance)
    {
        if (!reading) return;
        reading = false;
        Volatile.Write(ref watchErrors, 0);
        try
        {
            int fileErrors = __instance.cachedSaveFileErrorsWhileLoading?.Count ?? 0;
            if (readFailed || Volatile.Read(ref observedError) != 0 || partyReads != 1 || decodedPack == IntPtr.Zero ||
                __instance.isAskingBackup || fileErrors != 0 || !ActivePath(SaveManager.SavePath))
                throw new IOException($"partyCalls={partyReads} partyDestination={decodedPack!=IntPtr.Zero} readFailed={readFailed} partyError={observedError} backup={__instance.isAskingBackup} fileErrors={fileErrors} path={SaveManager.SavePath}");
            var after = SlotContent.Read(directory);
            if (after.Digest != opening.Digest) throw new IOException("Slot changed while native load was active");
            loaded = after;
            log.LogInfo($"DEPOSIT LOAD process={Process:N} slot={after.Digest} team={after.TeamDigest}");
        }
        catch (Exception e) { log.LogWarning("DEPOSIT load held " + e.Message); }
    }

    private static void BeginWrite(bool __0)
    {
        if (!verifying && !recipient) BeginTerminalSave(__0);
        originalBag = withdrawalBag = null;
        if (!verifying) { loaded = null; return; }
        try
        {
            if (!__0 || saveStarted || !ActivePath(SaveManager.SavePath) ||
                SlotContent.Read(directory).Digest != (recipient ? WithdrawalRuntime.BeforeSlot : ledger.Receipt.BeforeSlot))
                throw new InvalidOperationException("Unexpected native save generation");
            saveStarted = true;
        }
        catch (Exception e) { Volatile.Write(ref observedError, 1); log.LogWarning("DEPOSIT save held " + e.Message); }
    }

    private static void EndWrite()
    {
        if (verifying && saveStarted) saveReturned = true;
        if (terminalBefore!=null) terminalReturned = true;
    }

    private static void SaveStep(bool __result)
    {
        if (verifying && saveStarted && !__result) iteratorDone = true;
        if (terminalBefore!=null && !__result) terminalIteratorDone = true;
    }

    private static void ClearTerminalSave()
    {
        if(terminalBefore!=null) Volatile.Write(ref watchErrors,0);
        terminalBefore=terminalCompleted=null;
        terminalReturned=terminalIteratorDone=false;
    }

    private static void BeginTerminalSave(bool manual)
    {
        var prior=loaded ?? terminalCompleted;
        bool eligible=manual && VerifiedTerminalReadOnly;
        ClearTerminalSave();
        if(!eligible || prior==null) return;
        try
        {
            if(!ActivePath(SaveManager.SavePath) || SlotContent.Read(directory).Digest!=prior.Digest ||
                PlayerTeamManager.Instance.TeamInventory.Pointer!=decodedPack ||
                ObserveBag().Hash!=ledger.Receipt.AfterBag) return;
            terminalBefore=prior;
            terminalDeadline=Environment.TickCount64+45000;
            nextProbe=0;
            Volatile.Write(ref observedError,0);
            Volatile.Write(ref watchErrors,1);
        }
        catch(Exception e) { ClearTerminalSave(); log.LogWarning("WITHDRAW terminal save refused "+e.Message); }
    }

    private static void FinishTerminalSave()
    {
        try
        {
            if(Environment.TickCount64>=terminalDeadline || Volatile.Read(ref observedError)!=0)
                throw new InvalidOperationException("Timeout or native error");
            if(!terminalReturned || !terminalIteratorDone || SaveManager.Instance.IsSavingOrLoading) return;
            if(!ActivePath(SaveManager.SavePath) || PlayerTeamManager.Instance.TeamInventory.Pointer!=decodedPack)
                throw new InvalidOperationException("Native slot or party changed");
            var image=SlotContent.Read(directory);
            if(!image.FullyRewrittenFrom(terminalBefore)) return;
            var bag=ObserveBag();
            if(bag.Count!=1 || bag.Hash!=ledger.Receipt.AfterBag) throw new InvalidOperationException("Host funded bag changed");
            string before=terminalBefore.Digest;
            ClearTerminalSave();
            terminalCompleted=image;
            log.LogInfo($"WITHDRAW TERMINAL RESAVED id={ledger.Withdrawal.Id:N} process={Process:N} before={before} slot={image.Digest} pills=1 bag={bag.Hash} revision=4");
        }
        catch(IOException) { /* Writer may still be releasing the slot members. */ }
        catch(Exception e) { ClearTerminalSave(); log.LogWarning("WITHDRAW terminal save held "+e.Message); }
    }

    private static void Hold(string reason)
    {
        verifying = false;
        loaded = null;
        originalBag = withdrawalBag = null;
        Volatile.Write(ref watchErrors, 0);
        log.LogWarning("DEPOSIT save held " + reason);
    }

    private static void FinishWrite()
    {
        try
        {
            if (Environment.TickCount64 >= saveDeadline || Volatile.Read(ref observedError) != 0)
                throw new InvalidOperationException("Timeout or native error during manual save");
            if (!saveStarted || !saveReturned || !iteratorDone || SaveManager.Instance.IsSavingOrLoading) return;
            if (!ActivePath(SaveManager.SavePath)) throw new InvalidOperationException("Save0 selection changed");
            var save = SlotContent.Read(directory);
            if (!save.FullyRewrittenFrom(loaded)) return;
            if (recipient)
            {
                var persisted = ObserveBag(true);
                if (persisted.Count != 1) throw new InvalidDataException("Unexpected withdrawal inventory during save");
                WithdrawalRuntime.Saved(persisted.Hash, save.Digest);
                verifying = false;
                loaded = null;
                Volatile.Write(ref watchErrors, 0);
                return;
            }
            var current = ObserveBag();
            var r = ledger.Receipt;
            if (current.Count != 1 || current.Hash != r.AfterBag || !ledger.Saved(r.Id, Process, current.Hash, save.Digest))
                throw new InvalidOperationException("Completed native save contradicts removal evidence");
            verifying = false;
            loaded = null;
            Volatile.Write(ref watchErrors, 0);
            log.LogInfo($"DEPOSIT SAVED id={r.Id:N} process={Process:N} pills=1 bag={current.Hash} slot={save.Digest} freshReloadRequired=True");
        }
        catch (IOException) { /* The writer can still be flushing. The deadline bounds retries. */ }
        catch (Exception e) { Hold(e.Message); }
    }

    private static void OnLog(string message, string stack, LogType type)
    {
        if (Volatile.Read(ref watchErrors) != 0 && (type == LogType.Exception || type == LogType.Error || type == LogType.Assert))
            Volatile.Write(ref observedError, 1);
    }

    private static bool Roaming() =>
        Environment.CurrentManagedThreadId == mainThread && RoamingManager.IsRoamingMode &&
        RoamingManager.PlayerIsControlable && !RoamingManager.IsInStory && !RoamingManager.PrepareToBattle &&
        !GameManager.IsLoadingMap && MapManager.HasInstance && MapManager.Instance.GetCurMapID() == map &&
        PlayerTeamManager.HasInstance && SaveManager.HasInstance && !SaveManager.Instance.isAskingBackup &&
        !SaveManager.Instance.IsSavingOrLoading;

    private sealed record Bag(int Count, string Hash, string MinusOne);

    private static Bag ObserveBag(bool withdraw = false)
    {
        var team = PlayerTeamManager.Instance;
        var pack = team.TeamInventory ?? throw new InvalidDataException("Missing team bag");
        var state = team.dataContainer?.initedObject;
        if (state?.playerTeamInventory?.Pointer != pack.Pointer || pack.Contents.Count > 4096)
            throw new InvalidDataException("Unexpected bag owner or length");
        var items = pack.Contents;
        var currencies = new SortedDictionary<int, long>();
        if (pack.Currencies != null)
            foreach (var pair in pack.Currencies) currencies.Add((int)pair.Key, pair.Value);
        int count = pack.GetItemCountById(Pill);

        // Both hashes cover the exact same observation; only the selected stack count differs.
        using var before = new MemoryStream();
        using var after = new MemoryStream();
        using var original = new BinaryWriter(before, Encoding.UTF8, true);
        using var adjusted = new BinaryWriter(after, Encoding.UTF8, true);
        void Field(long n) { original.Write(n); adjusted.Write(n); }
        Field(pack.Capacity);
        Field(currencies.Count);
        foreach (var pair in currencies) { Field(pair.Key); Field(pair.Value); }
        var shortcuts = state.ShortcutItems;
        Field(shortcuts?.Count ?? -1);
        if (shortcuts != null) for (int i = 0; i < shortcuts.Count; i++) Field(shortcuts[i]);
        Field(items.Count - (withdraw && count != 0 ? 1 : 0));
        int stacks = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var row = items[i];
            if (row == null || !row.IsValid || row.Stack < 1 || row.modifyData != null)
                throw new InvalidDataException("Pilot requires valid bag rows without forge metadata");
            bool target = row.TempleteId == Pill;
            if (target && (++stacks != 1 || !row.IsStackable || row.IsForbidden || row.cachedEquipingCharacter != null ||
                row.CouldEquiping || row.Stack != count))
                throw new InvalidDataException("Revival Pill stack is ineligible");
            // The stock new-stack callback controls its transient IsNew UI flag. Existing
            // rows retain their order and all their original fields. Normalize only the
            // pilot pill row to its validated ordinary identity and count.
            if (withdraw && target) continue;
            Field(row.TempleteId);
            Field(row.IsNew ? 1 : 0);
            Field(row.IsForbidden ? 1 : 0);
            Field(row.cachedEquipingCharacter?.InstanceId ?? -1);
            original.Write((long)row.Stack);
            adjusted.Write((long)row.Stack - (target ? 1 : 0));
        }
        if ((stacks == 0) != (count == 0)) throw new InvalidDataException("Native count disagrees with contents");
        if (withdraw) { Field(Pill); original.Write((long)count); adjusted.Write(1L); }
        return new Bag(count, Hash(before), Hash(after));
    }

    private static string Hash(MemoryStream bytes) => Convert.ToHexString(SHA256.HashData(bytes.ToArray()));

    internal static void Tick()
    {
        if(terminalBefore!=null)
        {
            if(Environment.TickCount64>=nextProbe){nextProbe=Environment.TickCount64+250;FinishTerminalSave();}
            return;
        }
        if (verifying)
        {
            if (Environment.TickCount64 >= nextProbe) { nextProbe = Environment.TickCount64 + 250; FinishWrite(); }
            return;
        }
        if (hooks == null || loaded == null || Environment.TickCount64 < nextProbe || originalBag != null) return;
        nextProbe = Environment.TickCount64 + 500;
        try
        {
            if (!Roaming()) return;
            var bag = ObserveBag();
            var team = PlayerTeamManager.Instance;
            if (team.dataContainer?.initedObject?.Pointer != decodedParty ||
                team.TeamInventory?.Pointer != decodedPack || bag.Count != decodedCount)
                throw new IOException("Roaming party differs from the native LoadInto destination");
            if (SlotContent.Read(directory).Digest != loaded.Digest) throw new IOException("Loaded slot changed");
            originalBag = bag.Hash;
            log.LogInfo($"DEPOSIT BAG process={Process:N} pills={bag.Count} hash={bag.Hash} slot={loaded.Digest}");
            if (!VerifiedCommittedLoad && VerifiedTerminalReadOnly)
                log.LogInfo($"WITHDRAW TERMINAL READONLY id={ledger.Withdrawal.Id:N} process={Process:N} pills=1 bag={bag.Hash} slot={loaded.Digest} available=0 reserved=0 revision=4");
            if (recipient)
            {
                var recipientBag = ObserveBag(true);
                withdrawalBag = recipientBag.Hash;
                log.LogInfo($"WITHDRAW LOAD process={Process:N} pills={bag.Count} bag={withdrawalBag} slot={loaded.Digest} team={loaded.TeamDigest}");
                return;
            }
            var receipt = ledger.Receipt;
            if (receipt?.Phase == DepositPhase.Saved && receipt.OriginProcess != Process &&
                bag.Count == 1 && ledger.Commit(receipt.Id, Process, bag.Hash, loaded.Digest))
                log.LogInfo($"DEPOSIT COMMITTED id={receipt.Id:N} process={Process:N} pills=1 bag={bag.Hash} slot={loaded.Digest}");
        }
        catch (Exception e) { loaded = null; log.LogWarning("DEPOSIT checkpoint held " + e.Message); }
    }

    internal static (string Slot, string Before, string After) WithdrawalPreimage()
    {
        if (!recipient || !Roaming() || loaded == null || originalBag == null || verifying)
            throw new InvalidOperationException("No verified, controllable Join Save0");
        var bag = ObserveBag(true);
        var pack = PlayerTeamManager.Instance.TeamInventory;
        var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>().GetData(Pill);
        if (bag.Count != 0 || bag.Hash != withdrawalBag || ObserveBag().Hash != originalBag ||
            loaded.Digest != SlotContent.Read(directory).Digest || data == null || !data.IsStackable ||
            !EligibleDestination(pack, data))
            throw new InvalidOperationException("Ineligible Join preimage or insufficient native capacity");
        return (loaded.Digest, bag.Hash, bag.MinusOne);
    }

    // This game's stock stove grants to the zero-capacity personal party pack via
    // PickupPack -> MergeInto(false) -> GiveItemTo -> AddItem(ItemData, n, false).
    // Qualify that exact empty pack/scene. A different pack must pass stock HasSpace.
    private static bool StockEmptyParty(GameItemPack pack) =>
        recipient && map == 1301 && pack.Pointer == decodedPack &&
        PlayerTeamManager.Instance.dataContainer?.initedObject?.Pointer == decodedParty &&
        pack.Capacity == 0 && pack.Contents.Count == 0;

    private static bool EligibleDestination(GameItemPack pack, GameData.ItemData data) =>
        StockEmptyParty(pack) || (pack.Capacity > 0 && pack.HasSpace(data, 1));

    internal static void AddAndSave(string beforeSlot, string beforeBag, string afterBag)
    {
        var expected = WithdrawalPreimage();
        if (expected.Slot != beforeSlot || expected.Before != beforeBag || expected.After != afterBag)
            throw new InvalidOperationException("Join preimage differs from durable permit");
        Volatile.Write(ref observedError, 0);
        Volatile.Write(ref watchErrors, 1);
        try
        {
            var pack = PlayerTeamManager.Instance.TeamInventory;
            var data = BaseDataClass.GetGameData<GameData.ItemDataScriptObject>().GetData(Pill);
            if (data == null || !data.IsStackable || !EligibleDestination(pack, data))
                throw new InvalidOperationException("Native withdrawal eligibility changed");
            bool checkedCapacity = !StockEmptyParty(pack);
            log.LogInfo($"WITHDRAW NATIVE ADD item={Pill} count=1 capacity={pack.Capacity} slots={pack.Contents.Count} checkedCapacity={checkedCapacity} process={Process:N}");
            if (!pack.AddItem(data, 1, checkedCapacity))
                throw new InvalidOperationException("Native party AddItem returned false");
            var after = ObserveBag(true);
            if (after.Count != 1 || after.Hash != afterBag || Volatile.Read(ref observedError) != 0)
                throw new InvalidOperationException("Unexpected native add result");
            WithdrawalRuntime.Added(after.Hash);
            verifying = true;
            saveStarted = saveReturned = iteratorDone = false;
            saveDeadline = Environment.TickCount64 + 45000;
            nextProbe = 0;
            SaveManager.Instance.SaveManual(0, slotName ?? "", true);
            if (!saveStarted) Hold("Join SaveManual did not dispatch");
        }
        finally { if (!verifying) Volatile.Write(ref watchErrors, 0); }
    }

    internal static bool MatchingFreshLoad(string slot, string bag)
    {
        if (!recipient || !Roaming() || verifying || loaded?.Digest != slot || withdrawalBag != bag) return false;
        var current = ObserveBag(true);
        return current.Count == 1 && current.Hash == bag && SlotContent.Read(directory).Digest == slot;
    }

    internal static void Request(Guid id)
    {
        if (ledger == null || Environment.CurrentManagedThreadId != mainThread) return;
        try
        {
            if (ledger.Receipt != null || !Roaming() || loaded == null || originalBag == null)
                throw new InvalidOperationException($"Native request ineligible: receipt={ledger.Receipt?.Phase.ToString() ?? "None"} roaming={Roaming()} load={loaded!=null} bag={originalBag!=null}");
            var bag = ObserveBag();
            if (bag.Count != 2 || bag.Hash != originalBag || loaded.Digest != SlotContent.Read(directory).Digest)
                throw new InvalidOperationException("Expected unchanged native Save0 and one two-pill stack");
            var prior = loaded;
            if (!ledger.Begin(id, Process, prior.Digest, bag.Hash, bag.MinusOne)) return;
            log.LogInfo($"DEPOSIT INTENT id={id:N} process={Process:N} pills=2 bag={bag.Hash} slot={prior.Digest}");
            Volatile.Write(ref observedError, 0);
            Volatile.Write(ref watchErrors, 1);
            if (!PlayerTeamManager.Instance.RemoveItem(Pill, 1, false))
                throw new InvalidOperationException("Native removal returned false");
            var removed = ObserveBag();
            if (Volatile.Read(ref observedError) != 0 || removed.Count != 1 || removed.Hash != bag.MinusOne ||
                !ledger.Removed(id, Process, removed.Hash))
                throw new InvalidOperationException("Native removal did not produce the expected bag");
            log.LogInfo($"DEPOSIT REMOVED id={id:N} process={Process:N} pills=1 bag={removed.Hash}");
            verifying = true;
            saveStarted = saveReturned = iteratorDone = false;
            saveDeadline = Environment.TickCount64 + 45000;
            nextProbe = 0;
            SaveManager.Instance.SaveManual(0, slotName ?? "", true);
            if (!saveStarted) Hold("SaveManual did not dispatch the expected native writer");
        }
        catch (Exception e) { if (verifying) Hold(e.Message); else log.LogWarning("DEPOSIT REFUSED OR HELD " + e.Message); }
        finally { if (!verifying) Volatile.Write(ref watchErrors, 0); }
    }

    internal static void Stop()
    {
        ClearTerminalSave();
        if (errors != null) Application.remove_logMessageReceivedThreaded(errors);
        errors = null;
        hooks?.UnpatchSelf();
        hooks = null;
        ledger = null;
        loaded = opening = null;
        originalBag = null;
        reading = selected = verifying = false;
        Volatile.Write(ref watchErrors, 0);
    }
}
