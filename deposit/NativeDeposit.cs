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

    internal static void Install(ManualLogSource logger, StashLedger hostLedger)
    {
        if (hostLedger == null || ledger != null) throw new InvalidOperationException("Expected one Host ledger");
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string isolation = Environment.GetEnvironmentVariable("HERO_COOP_ISOLATION_ROOT");
        using var game = System.Diagnostics.Process.GetCurrentProcess();
        if (!string.Equals(profile, @"C:\Users\HeroHost", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(profile, isolation, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(game.MainModule.FileName, @"C:\HeroDual\Host\Wulin.exe", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Paths.BepInExRootPath, @"C:\HeroDual\Host\BepInEx", StringComparison.OrdinalIgnoreCase) ||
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
            log.LogInfo($"DEPOSIT READY process={Process:N} phase={ledger.Receipt?.Phase.ToString() ?? "None"}");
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
        if (verifying) Hold("Another load started during the deposit save");
        originalBag = null;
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
        if (verifying) Hold("Another load started during the deposit save");
        loaded = opening = null;
        originalBag = null;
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
        originalBag = null;
        if (!verifying) { loaded = null; return; }
        try
        {
            if (!__0 || saveStarted || !ActivePath(SaveManager.SavePath) ||
                SlotContent.Read(directory).Digest != ledger.Receipt.BeforeSlot)
                throw new InvalidOperationException("Unexpected native save generation");
            saveStarted = true;
        }
        catch (Exception e) { Volatile.Write(ref observedError, 1); log.LogWarning("DEPOSIT save held " + e.Message); }
    }

    private static void EndWrite()
    {
        if (verifying && saveStarted) saveReturned = true;
    }

    private static void SaveStep(bool __result)
    {
        if (verifying && saveStarted && !__result) iteratorDone = true;
    }

    private static void Hold(string reason)
    {
        verifying = false;
        loaded = null;
        originalBag = null;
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

    private static Bag ObserveBag()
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
        Field(items.Count);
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
            Field(row.TempleteId);
            Field(row.IsNew ? 1 : 0);
            Field(row.IsForbidden ? 1 : 0);
            Field(row.cachedEquipingCharacter?.InstanceId ?? -1);
            original.Write((long)row.Stack);
            adjusted.Write((long)row.Stack - (target ? 1 : 0));
        }
        if ((stacks == 0) != (count == 0)) throw new InvalidDataException("Native count disagrees with contents");
        return new Bag(count, Hash(before), Hash(after));
    }

    private static string Hash(MemoryStream bytes) => Convert.ToHexString(SHA256.HashData(bytes.ToArray()));

    internal static void Tick()
    {
        if (verifying)
        {
            if (Environment.TickCount64 >= nextProbe) { nextProbe = Environment.TickCount64 + 250; FinishWrite(); }
            return;
        }
        if (ledger == null || loaded == null || Environment.TickCount64 < nextProbe || originalBag != null) return;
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
            var receipt = ledger.Receipt;
            if (receipt?.Phase == DepositPhase.Saved && receipt.OriginProcess != Process &&
                bag.Count == 1 && ledger.Commit(receipt.Id, Process, bag.Hash, loaded.Digest))
                log.LogInfo($"DEPOSIT COMMITTED id={receipt.Id:N} process={Process:N} pills=1 bag={bag.Hash} slot={loaded.Digest}");
        }
        catch (Exception e) { loaded = null; log.LogWarning("DEPOSIT checkpoint held " + e.Message); }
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
