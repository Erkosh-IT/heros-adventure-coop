using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using HerosAdventureCoop.Battle;

static class Program
{
    static void Need(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
    static void Until(string label, Func<bool> done, Action tick)
    {
        var t = Stopwatch.StartNew();
        while (!done() && t.ElapsedMilliseconds < 8500) { tick(); Thread.Sleep(10); }
        Need(done(), label);
    }
    static void Pump(int ms, Action tick)
    {
        var t = Stopwatch.StartNew();
        while (t.ElapsedMilliseconds < ms) { tick(); Thread.Sleep(10); }
    }
    static void Main()
    {
        LearnedSkillTests.Run(Need);
        LearnedSkillV103Tests.Run(Need);
        CharacterSnapshotTests.Run(Need);
        MultipleBuildTests.Run(Need);
        const string captured = """{"v":1,"map":1001,"mode":2,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,4,0,138,138,590,590,0,0,0,0,0,1],[20047,20047,1,1,8,3,68,68,1,1,0,0,0,0,0,1]]}""";
        bool Valid(string snapshot) => BoundTurnSample.Matches(snapshot,1001,-1,100401,0,4,0,138,590);
        Need(!Valid(captured.Replace("\"turn\":-1","\"turn\":null")) && Valid(captured),
            "null scheduler handoff can be followed by the actual bound actor readback from stage 079");
        foreach(var invalid in new[]{ "[]", "null", "{", "{}", captured.Replace("100401,0,0,4","null,0,0,4"),
            captured.Replace("\"v\":1","\"v\":2"), captured.Replace("\"map\":1001","\"map\":null"),
            captured.Replace("\"outcome\":null","\"outcome\":\"Victory\""),captured.Replace("[-1,100401","[1,100401") })
            Need(!Valid(invalid),"reject malformed, stale or unrelated native readback");
        int port;
        using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            port = ((IPEndPoint)socket.Client.LocalEndPoint).Port;
        var token = Guid.NewGuid().ToString("N");
        using var host = new DefenceChannel(true, "127.0.0.1", port, token);
        using var join = new DefenceChannel(false, "127.0.0.1", port, token);
        var encounter = Guid.NewGuid();
        var accepted = Guid.Empty;
        var valid = new DefenceBinding(11, 22, 3, new string('A', 64), true, true, "wait,move:6:2,attack:20047");
        var proof = valid with { RecipientBound = false };
        int dispatches = 0;
        bool legal = true, confirmed = false, throwAfterDispatch = false;
        void Host() => host.HostTick(encounter, proof, (p,c) => p == proof && legal,
            (p,c) => { dispatches++; if (throwAfterDispatch) throw new ApplicationException("native exception"); },
            (p,c) => confirmed && p.Unit == 22);
        void Join() => join.JoinTick(accepted);
        void Both() { Host(); Join(); }
        Pump(1200, Both);
        Need(host.State == DefenceState.Inactive && !join.Request(accepted,join.Ticket,"wait") && dispatches == 0, "unbound actor cannot be commandeered");
        Need(!(valid with { Unit = valid.HostUnit }).Valid && !(valid with { TemporaryAlliedActor = false }).Valid &&
            !(valid with { NativeDigest = "invalid" }).Valid, "owner alias, permanent actor and invalid readback rejected");
        proof = valid;
        Until("bound actor offer created on host", () => host.State == DefenceState.Offered, Both);
        Pump(600, Both);
        Need(join.State == DefenceState.Inactive && !join.Request(accepted,join.Ticket,"wait"), "no offer or action without voluntary participation");
        accepted = encounter;
        Until("guest receives authenticated offer", () => join.State == DefenceState.Offered, Both);
        Need(join.Request(accepted,join.Ticket,"wait") && !join.Request(accepted,join.Ticket,"wait"), "one explicit selection, duplicate input rejected");
        // The first request is still queued locally. Replace the native turn before transmitting it.
        proof = valid with { Activation = valid.Activation + 1 };
        Until("old request superseded by distinct native turn", () => join.State == DefenceState.Offered && join.Revision == 2, Both);
        Need(dispatches == 0 && join.Request(accepted,join.Ticket,"wait"), "stale turn does not dispatch, new selection allowed");
        Until("host dispatches exactly one native callback for valid selection", () => dispatches == 1, Both);
        Pump(1000, Both);
        Need(host.State == DefenceState.Applying && join.State == DefenceState.Applying && dispatches == 1,
            "network retries during unproven apply cannot repeat native callback");
        confirmed = true;
        Until("guest receives host proof confirmation", () => join.State == DefenceState.Confirmed, Both);
        Need(host.State == DefenceState.Confirmed && !join.Request(accepted,join.Ticket,"wait") && dispatches == 1,
            "settled operation cannot rearm within encounter");

        var firstTicket=join.Ticket;
        Need(!join.Request(encounter,firstTicket,"attack:20047"),"old completed ticket cannot dispatch another choice");
        proof=proof with {Activation=proof.Activation+1};
        Until("next native activation offers fresh ticket after commit acknowledgment",()=>join.State==DefenceState.Offered,Both);
        Need(firstTicket!=join.Ticket && !join.Request(encounter,firstTicket,"move:6:2") &&
            !join.Request(Guid.NewGuid(),join.Ticket,"move:6:2") && !join.Request(encounter,join.Ticket,"move:7:2") &&
            !join.Request(encounter,join.Ticket,"attack:100401") && !join.Request(encounter,join.Ticket,"attack:020047"),
            "stale ticket, wrong encounter, illegal grid, allied target and noncanonical id rejected");
        Need(join.Request(encounter,join.Ticket,"move:6:2"),"accept offered native movement");
        Until("move reserved once",()=>dispatches==2,Both);
        Until("move committed and acknowledged on Join",()=>join.State==DefenceState.Confirmed,Both);
        var moveTicket=join.Ticket;
        proof=proof with {NativeDigest=new string('B',64),Choices="wait,attack:20047"};
        Until("moved fighter can act again on same native activation",()=>join.State==DefenceState.Offered,Both);
        Need(!join.Request(encounter,moveTicket,"attack:20047") && join.Request(encounter,join.Ticket,"attack:20047"),"exact enemy authorized after committed move");
        Until("attack committed once",()=>join.State==DefenceState.Confirmed,Both);
        Need(dispatches==3 && host.LastConfirmed=="attack:20047" && join.LastConfirmed=="attack:20047","authenticated attack confirmation");
        proof=proof with {NativeDigest=new string('C',64)};
        Pump(700,Both);
        Need(join.State==DefenceState.Confirmed && dispatches==3,"changed HP snapshot cannot reopen a completed attack on the same native activation");

        accepted = encounter = Guid.NewGuid();
        confirmed = false;
        Until("second encounter offers distinct binding", () => { Both(); return join.State == DefenceState.Offered; }, () => {});
        legal = false;
        Need(join.Request(accepted,join.Ticket,"wait"), "second encounter accepts a new choice");
        Until("illegal native input held on both peers", () => host.State == DefenceState.Held && join.State == DefenceState.Held, Both);
        legal = true;
        Pump(850, Both);
        Need(dispatches == 3, "previously rejected request cannot execute later");

        accepted = encounter = Guid.NewGuid();
        Until("new encounter negotiation after hold", () => { Both(); return join.State == DefenceState.Offered; }, () => {});
        throwAfterDispatch = true;
        Need(join.Request(accepted,join.Ticket,"wait"), "third encounter action selected");
        bool nativeException = false;
        void Guarded()
        {
            try { Both(); } catch (ApplicationException) { nativeException = true; }
        }
        Until("uncertain native exception transmitted as hold", () => nativeException && join.State == DefenceState.Held, Guarded);
        Pump(1000, Guarded);
        Need(dispatches == 4 && host.State == DefenceState.Held, "ambiguous native result never retried");

        accepted = encounter = Guid.NewGuid();
        Until("new binding negotiated for disconnect test", () => { Both(); return join.State == DefenceState.Offered; }, () => {});
        Until("authenticated peer loss freezes offered turn", () => host.State == DefenceState.Held, Host);
        Pump(5500, Join);
        Until("reconnect leaves disconnected encounter held", () => join.State == DefenceState.Held, Both);
        Need(!join.Request(accepted,join.Ticket,"wait") && dispatches == 4, "disconnected action cannot run on reconnect");

        accepted=encounter=Guid.NewGuid(); legal=true; throwAfterDispatch=false; confirmed=false;
        Until("fresh encounter after safely held disconnect",()=>join.Encounter==encounter && join.State==DefenceState.Offered,Both);
        var finalAttack=join.Ticket;
        Need(join.Request(encounter,finalAttack,"attack:20047"),"select native attack before disconnect");
        Until("host applied native effect once",()=>dispatches==5,Both);
        confirmed=true;
        // Host retains and retransmits the completion. The old Join never sees it.
        Until("lose peer after native commit but before receipt",()=>host.State==DefenceState.Held,Host);
        Pump(5500,Join);
        Until("fresh session cannot replay already applied attack",()=>join.State==DefenceState.Held,Both);
        Need(host.LastConfirmed=="attack:20047" && host.LastConfirmedTicket==finalAttack && dispatches==5 &&
            !join.Request(encounter,finalAttack,"attack:20047"),"one recorded attack despite lost final and reconnect");
    }
}
