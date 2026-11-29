using System;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using HerosAdventureCoop.Net;
using WuLin;

namespace HerosAdventureCoop;

internal sealed class SharedPickup : IPickupAuthority
{
    private static SharedPickup active;
    private readonly ManualLogSource log;
    private readonly int actor;
    private readonly PickupChannel channel;
    private readonly ShrineNative native;
    private PickupJournal journal;
    private readonly Harmony lifecycle = new("local.herosadventure.coop.shrine.lifecycle");
    private ShrineSample sample;
    private string lastWire, lastProblem;
    private bool disabled, waitForPosition, hadPeer;

    internal static PickupTarget CreateTarget(string token) =>
        new(1301, 11, 23204, 2, 2, 2, 0, 2, PickupTarget.CampaignId(token));

    private SharedPickup(ManualLogSource logger, bool host, PickupChannel channel)
    {
        log = logger;
        actor = host ? 0 : 1;
        this.channel = channel;
        native = new ShrineNative(log, Click);
    }

    internal static void Install(ManualLogSource log, bool host, string token, PickupChannel channel)
    {
        var self = new SharedPickup(log, host, channel);
        active = self;
        self.native.Install();
        try
        {
            self.journal = new PickupJournal(Paths.BepInExRootPath, PickupTarget.CampaignId(token), self.actor);
            var tick = new HarmonyMethod(typeof(SharedPickup), nameof(Tick));
            tick.after = new[]{"local.herosadventure.coop.visual"};
            self.lifecycle.Patch(AccessTools.DeclaredMethod(typeof(RoamingManager), "Update", Type.EmptyTypes), postfix: tick);
            log.LogInfo($"PICKUP READY actor={self.actor} map=1301 building=11 item=23204 quantity=2 phase={self.journal.Current.Phase}");
        }
        catch (Exception error) { self.Fail(error); }
    }

    private static void Tick(RoamingManager __instance)
    {
        var self = active;
        if (self == null || self.disabled) return;
        try
        {
            self.sample = self.native.Observe(__instance);
            bool matches = self.sample.Ready &&
                (!self.sample.Picked || self.journal.Current.Native != NativeReceipt.None);
            self.channel.Pump(matches,self);
            bool live = self.channel.Negotiated;
            if (!live && self.hadPeer)
            {
                self.waitForPosition = false;
                self.native.ForgetClick();
            }
            self.hadPeer = live;
            if (self.waitForPosition)
                self.waitForPosition = live && self.native.CanGrant && !self.channel.TryRequest();
            string wire = self.channel.LastEvent;
            if (wire != self.lastWire)
            {
                self.log.LogInfo($"PICKUP LINK actor={self.actor} {wire}");
                self.lastWire = wire;
            }
        }
        catch (Exception error) { self.Fail(error); }
    }

    private void Click(ShrineSample clicked)
    {
        if (disabled || journal == null || !clicked.Ready || clicked.Picked) return;
        try
        {
            sample = clicked;
            if (!channel.Negotiated) { Problem("waiting for compatible peer"); return; }
            var state = journal.Current;
            if (state.Phase == PickupPhase.Free && !state.Intent)
                journal.Save(state with {Intent = true});
            bool queued = channel.TryRequest();
            waitForPosition = !queued && channel.KnownState?.Phase == PickupPhase.Free;
            log.LogInfo($"PICKUP CLICK actor={actor} queued={queued} count={clicked.Count} picked={clicked.Picked} grid={clicked.Position}");
        }
        catch (Exception e) { Fail(e); }
    }

    public PickupRecord? ReadHost() => actor == 0 && journal != null ? journal.Current.Claim : null;

    public PickupRecord? Reserve(int who, long requestId, GridPosition local, GridPosition remote)
    {
        var state = journal.Current;
        var requester = who == 0 ? local : remote;
        if (actor != 0 || who is < 0 or > 1 || state.Phase != PickupPhase.Free ||
            !sample.Ready || sample.Picked || sample.Position != local || !InReach(requester) ||
            (who == 0 && (!state.Intent || !native.CanGrant))) return null;
        long receipt;
        do { receipt = BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8), 0) & long.MaxValue; } while (receipt == 0);
        journal.Save(state with {Phase=PickupPhase.Reserved, Winner=who, Receipt=receipt});
        log.LogInfo($"PICKUP RESERVED winner={who} request={requestId} receipt={receipt} grid={requester}");
        return journal.Current.Claim;
    }

    private static bool InReach(GridPosition p) =>
        p.Map == 1301 && p.Z == 0 && Math.Abs((long)p.X - 2) + Math.Abs((long)p.Y - 2) <= 2;

    private bool SameReceipt(Progress state, PickupRecord claim) =>
        state.Receipt == 0 || (state.Receipt == claim.Receipt && state.Winner == claim.Winner);

    public bool GrantOnce(PickupRecord claim, GridPosition local, GridPosition remote)
    {
        var state = journal.Current;
        if (!sample.Ready || !state.Intent || claim.Winner != actor || claim.Receipt <= 0 ||
            !SameReceipt(state,claim) || sample.Position != local || remote.Map != 1301) return false;
        if (state.Native == NativeReceipt.Granted)
        {
            if (!sample.Picked) Problem("winner loaded a save without its verified pickup; grant withheld");
            else if (claim.Phase == PickupPhase.Collected && state.Phase == PickupPhase.Reserved)
                journal.Save(state with {Phase=PickupPhase.Collected});
            return sample.Picked;
        }
        if (state.Native == NativeReceipt.Granting)
        {
            // A stopped process may have completed the native call before flushing its receipt.
            if (sample.Picked && sample.Count == (long)state.Before + 2)
            {
                journal.Save(state with {Native=NativeReceipt.Granted});
                log.LogInfo($"PICKUP RECOVERED winner={actor} receipt={claim.Receipt} count={sample.Count} picked=True");
                return true;
            }
            Problem("uncertain native grant; awaiting matching saved count and picked bit");
            return false;
        }
        if (claim.Phase != PickupPhase.Reserved || sample.Picked || !InReach(local) || !native.CanGrant)
            return false;
        var writing = state with { Phase=PickupPhase.Reserved, Winner=actor, Receipt=claim.Receipt,
            Native=NativeReceipt.Granting, Before=sample.Count };
        journal.Save(writing);
        var result = native.Grant(sample.Count);
        if (result == ShrineApply.Deferred)
        {
            // The adapter guarantees the native action was never invoked in this case.
            journal.Save(writing with {Native=NativeReceipt.None, Before=-1});
            return false;
        }
        if (result != ShrineApply.Verified) { Problem("native grant unresolved; no repeat or inventory rollback"); return false; }
        journal.Save(writing with {Native=NativeReceipt.Granted});
        log.LogInfo($"PICKUP GRANTED winner={actor} receipt={claim.Receipt} before={writing.Before} after={writing.Before+2} picked=True");
        return true;
    }

    public bool Confirm(PickupRecord claim)
    {
        var state = journal.Current;
        if (actor != 0 || state.Phase == PickupPhase.Free || claim.Receipt != state.Receipt ||
            claim.Winner != state.Winner || (state.Winner == 0 && state.Native != NativeReceipt.Granted)) return false;
        if (state.Phase == PickupPhase.Collected) return true;
        journal.Save(state with {Phase=PickupPhase.Collected});
        log.LogInfo($"PICKUP COMMITTED winner={state.Winner} receipt={state.Receipt}");
        return true;
    }

    public bool MarkEmptyOnce(PickupRecord claim)
    {
        var state = journal.Current;
        if (!sample.Ready || claim.Phase != PickupPhase.Collected || claim.Winner == actor ||
            claim.Receipt <= 0 || !SameReceipt(state,claim)) return false;
        if (state.Native == NativeReceipt.Marked && sample.Picked) return true;
        if (sample.Picked)
        {
            if (state.Native != NativeReceipt.Marking || sample.Count != state.Before) return false;
            journal.Save(state with {Native=NativeReceipt.Marked});
            return true;
        }
        var marking = state with {Phase=PickupPhase.Collected, Winner=claim.Winner, Receipt=claim.Receipt,
            Native=NativeReceipt.Marking, Before=sample.Count};
        journal.Save(marking);
        if (native.Mark(sample.Count) != ShrineApply.Verified) return false;
        journal.Save(marking with {Native=NativeReceipt.Marked});
        log.LogInfo($"PICKUP EMPTY actor={actor} winner={claim.Winner} receipt={claim.Receipt} before={sample.Count} after={sample.Count} picked=True");
        return true;
    }

    private void Problem(string message)
    {
        if (message != lastProblem) log.LogWarning("PICKUP HOLD " + message);
        lastProblem = message;
    }
    private void Fail(Exception error)
    {
        disabled = true;
        log.LogError($"PICKUP DISABLED actor={actor} {error}");
    }
    internal static void Stop()
    {
        var self = active;
        active = null;
        if (self == null) return;
        self.lifecycle.UnpatchSelf();
        self.native.Dispose();
        self.journal?.Dispose();
    }
}
