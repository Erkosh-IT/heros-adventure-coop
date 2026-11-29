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

internal sealed class NativeStashBag : ITransferBag, INativeEligibility, IStashItemName
{
    private const int Pill = 23204;
    private const string Account = "76561197960287930";
    private static readonly Guid Process = ProcessIdentity();
    private static ManualLogSource log;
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
    private static BagIntent armed;
    private static Guid transaction;
    private static BagSave completed;
    private static bool blocked;
    private static string blockedReason;
    private static int target;
    public Guid ProcessId => Process;
    public int? Count => Roaming() ? PlayerTeamManager.Instance.TeamInventory?.GetItemCountById(Pill) : null;
    // The only supported template is 23204. Its native UnitName is a quantity classifier.
    public string ItemName => "Revival Pill";
    private static Guid ProcessIdentity()
    {
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(current.Id);
        writer.Write(current.StartTime.ToUniversalTime().Ticks);
        return new Guid(SHA256.HashData(bytes.ToArray()).AsSpan(0, 16));
    }

    internal static NativeStashBag Install(ManualLogSource logger,bool join)
    {
        if(hooks != null) throw new InvalidOperationException("Already observing Save0");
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
        mainThread = Environment.CurrentManagedThreadId;
        try
        {
            hooks = new Harmony("local.herosadventure.coop.stash98.save0");
            Patch("Load", new[] { typeof(SaveManager.SaveDataInfo) }, nameof(Select), null);
            Patch("Load", Type.EmptyTypes, nameof(BeginRead), nameof(EndRead));
            Patch("ReportSaveFileErrorWhileLoading", new[] { typeof(string) }, nameof(ReadError), null);
            var teamLoad = AccessTools.DeclaredMethod(typeof(SaveObjectPlayerTeam), "LoadInto", new[] { typeof(SaveObjectBase) })
                ?? throw new MissingMethodException("SaveObjectPlayerTeam.LoadInto");
            hooks.Patch(teamLoad, prefix: new HarmonyMethod(typeof(NativeStashBag), nameof(BeginParty)),
                postfix: new HarmonyMethod(typeof(NativeStashBag), nameof(EndParty)));
            Patch("Save", new[] { typeof(bool) }, nameof(BeginWrite), nameof(EndWrite));
            var coroutine = typeof(SaveManager).GetNestedType("_SaveAsync_d__64", BindingFlags.Public | BindingFlags.NonPublic);
            var step = AccessTools.DeclaredMethod(coroutine, "MoveNext", Type.EmptyTypes) ?? throw new MissingMethodException("SaveAsync.MoveNext");
            hooks.Patch(step, postfix: new HarmonyMethod(typeof(NativeStashBag), nameof(SaveStep)));
            errors = (Action<string, string, LogType>)OnLog;
            Application.add_logMessageReceivedThreaded(errors);
            return new NativeStashBag();
        }
        catch {Stop();throw;}
    }
    private static void Patch(string name, Type[] args, string prefix, string postfix)
    {
        var method = AccessTools.DeclaredMethod(typeof(SaveManager), name, args) ?? throw new MissingMethodException(name);
        hooks.Patch(method, prefix: new HarmonyMethod(typeof(NativeStashBag), prefix),
            postfix: postfix == null ? null : new HarmonyMethod(typeof(NativeStashBag), postfix));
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
                SlotContent.Read(directory).Digest != armed.Slot)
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

    private sealed record Bag(int Count, string Hash, string AfterHash);
    private static Bag ObserveBag(int delta = 0)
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
        Field(items.Count - (count != 0 ? 1 : 0));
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
            if (target) continue;
            Field(row.TempleteId);
            Field(row.IsNew ? 1 : 0);
            Field(row.IsForbidden ? 1 : 0);
            Field(row.cachedEquipingCharacter?.InstanceId ?? -1);
            Field(row.Stack);
        }
        if ((stacks == 0) != (count == 0)) throw new InvalidDataException("Native count disagrees with contents");
        Field(Pill); original.Write((long)count); adjusted.Write((long)count + delta);
        return new Bag(count, Hash(before), Hash(after));
    }

    private static string Hash(MemoryStream bytes) => Convert.ToHexString(SHA256.HashData(bytes.ToArray()));

    public bool CanPrepare(bool deposit,int quantity,out string reason)
    {
        reason=null;
        if(blocked) reason="Native verification failed: "+blockedReason;
        else if(verifying) reason="Saving native inventory";
        else if(loaded==null || originalBag==null || !Roaming()) reason="Save and load manual Save0, then enter roaming";
        else if(quantity<1) reason="Select a positive quantity";
        else if(deposit && Count<quantity) reason="Insufficient Revival Pills";
        else if(!deposit)
        {
            var pack=PlayerTeamManager.Instance.TeamInventory;
            var data=BaseDataClass.GetGameData<GameData.ItemDataScriptObject>().GetData(Pill);
            if(data==null || !data.IsStackable || (!StockEmpty(pack,quantity) && !pack.HasSpace(data,quantity)))
                reason="Insufficient native bag capacity";
        }
        return reason==null;
    }

    public BagIntent Prepare(bool deposit,int quantity)
    {
        if(!CanPrepare(deposit,quantity,out var reason)) throw new InvalidOperationException(reason);
        var bag=ObserveBag(deposit ? -quantity : quantity);
        if(bag.Hash!=originalBag || loaded.Digest!=SlotContent.Read(directory).Digest ||
            PlayerTeamManager.Instance.TeamInventory.Pointer!=decodedPack ||
            PlayerTeamManager.Instance.dataContainer?.initedObject?.Pointer!=decodedParty)
            throw new InvalidOperationException("Inventory or checkpoint changed; save and reload");
        return new BagIntent(Process,loaded.Digest,bag.Hash,bag.AfterHash,bag.Count);
    }

    private static bool StockEmpty(GameItemPack pack,int quantity) =>
        quantity==1 && map==1301 && pack.Capacity==0 && pack.Contents.Count==0 && pack.Pointer==decodedPack;

    public void Apply(Guid receipt,bool deposit,int quantity,BagIntent expected,Action recordApplied)
    {
        if(recordApplied==null || receipt==Guid.Empty || transaction==receipt || Prepare(deposit,quantity)!=expected)
            throw new InvalidOperationException("Receipt no longer matches native preimage");
        transaction=receipt; armed=expected; completed=null;
        target=checked(expected.Count+(deposit ? -quantity : quantity));
        Volatile.Write(ref observedError,0);
        Volatile.Write(ref watchErrors,1);
        try
        {
            var team=PlayerTeamManager.Instance;
            var pack=team.TeamInventory;
            var data=BaseDataClass.GetGameData<GameData.ItemDataScriptObject>().GetData(Pill);
            bool applied=deposit ? team.RemoveItem(Pill,quantity,false) : pack.AddItem(data,quantity,!StockEmpty(pack,quantity));
            var bag=ObserveBag();
            if(!applied || bag.Count!=target || bag.Hash!=expected.After || Volatile.Read(ref observedError)!=0)
                throw new IOException("Native inventory delta disagrees with receipt");
            recordApplied();
            log.LogInfo($"STASH98 APPLIED receipt={receipt:N} process={Process:N} pills={bag.Count} bag={bag.Hash}");
            verifying=true; saveStarted=saveReturned=iteratorDone=false;
            saveDeadline=Environment.TickCount64+45000; nextProbe=0;
            SaveManager.Instance.SaveManual(0,slotName ?? "",true);
            if(!saveStarted) throw new IOException("Manual Save0 writer did not start");
        }
        catch(Exception e){Hold(e.Message);throw;}
    }

    private static void Hold(string reason)
    {
        blocked=true;blockedReason=reason;verifying=false;completed=null;
        Volatile.Write(ref watchErrors,0);
        log.LogWarning("STASH98 native hold "+reason);
    }

    public BagSave Saved(Guid receipt)
    {
        if(transaction!=receipt) return null;
        if(blocked) throw new InvalidOperationException("Save0 verification held: "+blockedReason);
        return completed;
    }

    public bool VerifyFresh(BagIntent intent,BagSave saved) =>
        !blocked && !verifying && saved!=null && intent.Writer!=Process && Roaming() &&
        loaded?.Digest==saved.Slot && originalBag==saved.Bag && intent.After==saved.Bag &&
        ObserveBag().Hash==saved.Bag && SlotContent.Read(directory).Digest==saved.Slot;

    internal static void Tick()
    {
        if(hooks==null || blocked || Environment.TickCount64<nextProbe) return;
        nextProbe=Environment.TickCount64+300;
        try
        {
            if(verifying)
            {
                if(Environment.TickCount64>=saveDeadline || Volatile.Read(ref observedError)!=0)
                    throw new IOException("Native save timed out or reported an error");
                if(!saveStarted || !saveReturned || !iteratorDone || SaveManager.Instance.IsSavingOrLoading) return;
                if(!ActivePath(SaveManager.SavePath)) throw new IOException("Manual slot changed");
                var saved=SlotContent.Read(directory);
                if(!saved.FullyRewrittenFrom(loaded)) return;
                var bag=ObserveBag();
                if(bag.Hash!=armed.After || bag.Count!=target) throw new IOException("Bag changed during Save0");
                completed=new BagSave(saved.Digest,bag.Hash);
                verifying=false;loaded=null;originalBag=null;
                Volatile.Write(ref watchErrors,0);
                log.LogInfo($"STASH98 SAVED receipt={transaction:N} slot={saved.Digest} pills={bag.Count}");
                return;
            }
            if(loaded==null || originalBag!=null || !Roaming()) return;
            var observed=ObserveBag();
            if(PlayerTeamManager.Instance.dataContainer?.initedObject?.Pointer!=decodedParty ||
               PlayerTeamManager.Instance.TeamInventory.Pointer!=decodedPack || observed.Count!=decodedCount ||
               SlotContent.Read(directory).Digest!=loaded.Digest) throw new IOException("Loaded party or Save0 changed");
            originalBag=observed.Hash;
            log.LogInfo($"STASH98 LOADED process={Process:N} slot={loaded.Digest} pills={observed.Count} bag={originalBag}");
        }
        catch(Exception e){Hold(e.Message);}
    }

    internal static void Stop()
    {
        // Detach references first: cleanup is also called from partial startup failure.
        var oldErrors=errors;errors=null;
        var oldHooks=hooks;hooks=null;
        try { if(oldErrors!=null) Application.remove_logMessageReceivedThreaded(oldErrors); }
        catch(Exception e) { try { log?.LogWarning("STASH98 log callback cleanup failed: "+e); } catch { } }
        try { oldHooks?.UnpatchSelf(); }
        catch(Exception e) { try { log?.LogWarning("STASH98 Harmony cleanup failed: "+e); } catch { } }
        loaded=opening=null;originalBag=null;
        blocked=reading=selected=verifying=false;blockedReason=null;completed=null;armed=null;transaction=Guid.Empty;
        Volatile.Write(ref watchErrors,0);
    }
}
