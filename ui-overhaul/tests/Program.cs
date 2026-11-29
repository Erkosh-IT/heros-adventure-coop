using System;
using System.Collections.Generic;
using HerosAdventureCoop.Ui;

static class Program
{
    static int passed;
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
        passed++;
    }

    static void Main()
    {
        var stashIntents = new List<TransferIntent>();
        var stashSink = new TransferSink(intent => { stashIntents.Add(intent); return true; });
        var stash = new StashPresenter(stashSink);
        stash.SetEligibility(true);
        Check(!stash.Open(), "stash stays closed until an authoritative snapshot is ready");

        var session = Guid.NewGuid();
        var campaign = Guid.NewGuid();
        var pill = new StashRow(23204, "Revival Pill", "item:23204", 4, 3, 1, true, "");
        var unknown = new StashRow(27103, "Unknown fixture", "item:27103", null, null, 2, false, "Unsupported transfer");
        var snapshot = new StashSnapshot(session, campaign, 4, true, false,
            new[] { pill, unknown }, TransferStatus.Idle, "Ready", 99, 99);
        Check(stash.SetSnapshot(snapshot) && stash.Open(), "stash opens with a ready snapshot");
        Check(stash.Select(23204) && stash.SetQuantity(2), "pill selection and positive quantity are accepted");
        Check(!stash.Select(27103), "unsupported second fixture row is not selectable");
        Check(!stash.SetQuantity(0) && stash.Quantity == 2, "zero quantity is rejected");
        Check(stash.Confirm(TransferDirection.Deposit), "one deposit intent is emitted");
        Check(stashIntents.Count == 1 && stashIntents[0].ItemId == 23204 &&
            stashIntents[0].Direction == TransferDirection.Deposit &&
            stashIntents[0].Quantity == 2 && stashIntents[0].ExpectedRevision == 4,
            "confirm emits one complete expected-revision intent");
        Check(!stash.Confirm(TransferDirection.Withdraw), "double confirmation emits no second intent");
        Check(stashIntents.Count == 1, "double-click protection is retained");

        stash.SetSnapshot(snapshot with
        {
            Revision = 5,
            Status = TransferStatus.Pending,
            StatusText = "Pending native receipt"
        });
        Check(!stash.Confirm(TransferDirection.Withdraw) &&
            stashIntents.Count == 1,
            "pending transfer state suppresses additional confirms");

        Check(stash.SetSnapshot(snapshot with
        {
            Revision = 6,
            ModalBlocked = true,
            StatusText = "Native menu open"
        }) && !stash.Opened,
            "native modal focus closes and suppresses the stash");

        stash.ResetSubmission();
        Check(!stash.SetSnapshot(snapshot with { Revision = 3 }), "stale revision is rejected");
        Check(!stash.SetSnapshot(snapshot with { Session = Guid.NewGuid() }), "campaign session mismatch is rejected");
        Check(stash.SetSnapshot(snapshot with
        {
            Revision = 7,
            Rows = new[] { unknown, pill }
        }), "row reorder keeps stash snapshot accepted");
        Check(stash.SelectedItemId == 23204, "selection remains keyed by item ID across row reordering");

        stash.SetEligibility(false);
        var hiddenBefore = stashIntents.Count;
        Check(!stash.Open() && !stash.Confirm(TransferDirection.Withdraw) &&
            stashIntents.Count == hiddenBefore,
            "hidden or dismissed stash emits no intent");

        var empty = new StashPresenter(new TransferSink(_ => true));
        empty.SetEligibility(true);
        Check(empty.SetSnapshot(snapshot with { Revision = 8, Rows = Array.Empty<StashRow>() }) &&
            empty.Open() && empty.Rows.Count == 0,
            "empty stash list remains usable");
        var longRows = new List<StashRow>();
        for (int i = 0; i < 40; i++)
            longRows.Add(new StashRow(10000 + i, "Translated item " + i, "tip:" + i,
                i, i % 3, i % 2, i % 4 != 0, i % 4 == 0 ? "Unsupported" : ""));
        Check(empty.SetSnapshot(snapshot with { Revision = 9, Rows = longRows }) &&
            empty.SetScroll(300f) && empty.Scroll == 300f,
            "long lists and scroll position are accepted");

        var noStock = new StashPresenter(new TransferSink(_ => true));
        noStock.SetEligibility(true);
        noStock.SetSnapshot(snapshot with
        {
            Revision = 10,
            Rows = new[] { pill with { PersonalCount = 0, SharedAvailable = 0, ReservedCount = 3 } }
        });
        noStock.Open();
        Check(noStock.Select(23204) &&
            !noStock.SetQuantity(1) && noStock.Quantity == 0,
            "reserved and zero-stock row cannot gain a positive quantity");
        Check(!noStock.SetQuantity(2), "quantity is bounded by selected direction and capacity");

        // v34: Multi-item Stash hotkey open/close toggle & non-pill item transfer intents
        var liveIntents = new List<TransferIntent>();
        var liveStash = new StashPresenter(new TransferSink(i => { liveIntents.Add(i); return true; }));
        liveStash.SetEligibility(false);
        Check(!liveStash.Open() && !liveStash.Opened, "v34 ineligible stash returns false from Open() and never reports Opened");
        var boarSkin = new StashRow(30101, "Wild boar skin", "item:30101", 3, 2, 0, true, "");
        var sword = new StashRow(10001, "Iron Sword", "item:10001", 0, 1, 0, true, "");
        liveStash.SetEligibility(true);
        Check(liveStash.SetSnapshot(new StashSnapshot(session, campaign, 1, true, false,
            new[] { boarSkin, sword }, TransferStatus.Idle, "Live Sync", 99, 99)),
            "v34 multi-item live stash snapshot accepted");
        Check(liveStash.Open() && liveStash.Opened, "v34 hotkey Open() succeeds when ready and eligible");
        Check(liveStash.Select(30101) && liveStash.SetQuantity(2) && liveStash.Confirm(TransferDirection.Deposit) &&
            liveIntents.Count == 1 && liveIntents[0].ItemId == 30101 && liveIntents[0].Direction == TransferDirection.Deposit && liveIntents[0].Quantity == 2,
            "v34 depositing non-pill crafting material emits expected TransferIntent");
        liveStash.ResetSubmission();
        Check(liveStash.Select(10001) && liveStash.Confirm(TransferDirection.Withdraw) &&
            liveIntents.Count == 2 && liveIntents[1].ItemId == 10001 && liveIntents[1].Direction == TransferDirection.Withdraw && liveIntents[1].Quantity == 1,
            "v34 withdrawing standard weapon emits expected TransferIntent");
        liveStash.Close();
        Check(!liveStash.Opened, "v34 hotkey Close() toggles Opened back to false");

        var battleSink = new BattleSink(intent => new BattleIntent(intent.Encounter, intent.Ticket, intent.Command));
        var battle = new BattlePresenter(battleSink);
        var encounter = Guid.NewGuid();
        var host = new BattleSnapshot(encounter, "ticket-a", new[]
        {
            new BattleChoice("wait", null, null, null, "Warten", "wait", true, ""),
            new BattleChoice("attack:33", 40201, 1, 33, "Angreifen", "skill:40201", true, "")
        }, 180, 44, 109, 21, 68, 12, 11, BattleState.JoinTurn, "");
        Check(battle.SetSnapshot(host) &&
            battle.Select("wait") && battle.Submit() &&
            battleSink.Intents.Count == 1 &&
            battleSink.Intents[0].Encounter == encounter &&
            battleSink.Intents[0].Ticket == "ticket-a" &&
            battleSink.Intents[0].Command == "wait",
            "translated Join labels submit the unchanged ticket and command");

        battle = new BattlePresenter(battleSink);
        Check(battle.SetSnapshot(host with { Ticket = "ticket-b" }) &&
            battle.Select("attack:33"),
            "multiple targets and skill choices can be selected");
        var oldTicket = battle.SelectedCommand;
        Check(battle.SetSnapshot(host with
        {
            Ticket = "ticket-c",
            Choices = new[]
            {
                new BattleChoice("attack:33", 40201, 1, 33, "Angreifen", "skill:40201", true, ""),
                new BattleChoice("attack:34", 40201, 1, 34, "Zweiten Gegner", "skill:40201", true, "")
            }
        }) && oldTicket == "attack:33" &&
            battle.Select("attack:34") && battle.Submit(),
            "changed tickets invalidate selection and exact command remains unchanged");

        var passiveOnly = new BattlePresenter(new BattleSink(_ => _));
        Check(passiveOnly.SetSnapshot(host with { State = BattleState.HostTurn }) &&
            passiveOnly.Snapshot.State == BattleState.HostTurn,
            "Host passive snapshot is represented");

        var passive = new BattlePresenter(new BattleSink(_ => _));
        passive.SetSnapshot(host with { State = BattleState.HostTurn, Ticket = "passive" });
        var passiveCount = battleSink.Intents.Count;
        Check(!passive.Select("wait") && !passive.Submit() &&
            battleSink.Intents.Count == passiveCount,
            "Host passive mode emits no battle intent");

        var unavailable = new BattlePresenter(new BattleSink(_ => _));
        Check(unavailable.SetSnapshot(host with
        {
            Ticket = "ticket-unavailable",
            Choices = new[]
            {
                new BattleChoice("attack:33", 40202, 3, 33, "Nicht verfügbar",
                    "skill:40202", false, "Insufficient EP", 9)
            }
        }) && !unavailable.Select("attack:33") &&
            !unavailable.Submit(),
            "unavailable skills are visually and behaviorally disabled");

        Check(passive.SetSnapshot(host with
        {
            State = BattleState.Confirmed,
            Ticket = "old-ticket"
        }) && passive.Snapshot.State == BattleState.Confirmed,
            "terminal and confirmed outcomes remain renderable");

        var layout = new UiLayout(800f, 1200f, 20f, 20f, 20f, 20f);
        Check(layout.Narrow && layout.Vertical &&
            layout.StashWidth > 0f && layout.StashWidth <= 800f * 0.46f,
            "narrow vertical layout stays within safe viewport bounds");
        layout = new UiLayout(1920f, 1080f, 40f, 30f, 40f, 30f);
        Check(!layout.Narrow && layout.StashWidth == 640f,
            "wide stash layout remains capped at one third of viewport");
        Check(layout.Contains(40f, 30f, 1880f, 1050f),
            "actual stash and combat layout fits the supplied safe area");
        Check(!layout.Contains(-1f, 30f, 1880f, 1050f) &&
            !layout.Contains(40f, 30f, 1921f, 1050f),
            "clipped safe-area bounds are rejected");

        var narrowLayout = new UiLayout(1024f, 576f, 0f, 0f, 0f, 0f);
        var narrowAnchors = narrowLayout.StashAnchors;
        Check(narrowAnchors.Bottom == 0.225f && narrowAnchors.Top == 0.675f &&
            narrowAnchors.ReferenceWidth == 1600f && narrowAnchors.ReferenceHeight == 900f,
            "1024x576 uses the lower compact stash and enlarged readable scale");
        Check(narrowLayout.Contains(
            narrowLayout.SafeLeft + narrowLayout.StashWidth * narrowAnchors.Left,
            narrowLayout.ViewportHeight * narrowAnchors.Bottom,
            narrowLayout.StashWidth,
            narrowLayout.ViewportHeight * narrowAnchors.Top),
            "narrow stash anchors stay inside the viewport");

        var largerLayout = new UiLayout(1518f, 814f, 0f, 0f, 0f, 0f);
        var largerAnchors = largerLayout.StashAnchors;
        Check(largerAnchors.Bottom == 0.31f && largerAnchors.Top == 0.76f &&
            largerAnchors.ReferenceWidth == 1920f,
            "larger QA resolution preserves the verified stash placement");

        Check(pill.TooltipKey == "item:23204" &&
            unknown.TooltipKey == "item:27103",
            "stash rows retain existing item tooltip keys");
        Check(host.Choices[1].IconKey == "skill:40201",
            "battle choices retain existing skill icon keys");

        var instantSink = new BattleSink(intent => intent);
        var instantJoin = new BattlePresenter(instantSink);
        var instantEncounter = Guid.NewGuid();
        var instantSnap = new BattleSnapshot(
            instantEncounter,
            "instant-ticket-1",
            new[]
            {
                new BattleChoice("wait", null, null, null, "Wait", null, true, ""),
                new BattleChoice("move:24:14", null, null, null, "Move to (24, 14)", null, true, ""),
                new BattleChoice("attack:1000010:40201", 40201, 1, 1000010, "Skill 40201 on Enemy 1000010", "skill:40201", true, "", 20)
            },
            105, 590, 105, 590, 68, 10, -1, BattleState.JoinTurn, null) { JoinPresent = true };
        instantJoin.SetSnapshot(instantSnap);
        Check(instantJoin.IsJoinTurn && instantJoin.Snapshot.JoinPresent &&
              instantJoin.Snapshot.JoinHp == 105 && instantJoin.Snapshot.JoinEp == 590 &&
              instantJoin.Select("wait") && instantJoin.Submit(),
            "BattleMode.Instant Join turn displays active Join HP/EP and submits wait/move/attack offers");

        Console.WriteLine($"{passed} presentation tests passed");
    }

    sealed class TransferSink : ITransferIntentSink
    {
        readonly Func<TransferIntent, bool> submit;
        internal TransferSink(Func<TransferIntent, bool> submit) => this.submit = submit;
        public bool Submit(TransferIntent intent) => submit(intent);
    }

    sealed class BattleSink : IBattleIntentSink
    {
        readonly Func<BattleIntent, BattleIntent> submit;
        internal List<BattleIntent> Intents { get; } = new();
        internal BattleSink(Func<BattleIntent, BattleIntent> submit) => this.submit = submit;
        public bool Submit(BattleIntent intent)
        {
            Intents.Add(submit(intent));
            return true;
        }
    }
}
