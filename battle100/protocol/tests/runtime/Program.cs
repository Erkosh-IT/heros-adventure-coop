using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;

static class Program
{
    static Type Copy(string name)
    {
        var context = new AssemblyLoadContext(name, isCollectible: true);
        return context.LoadFromAssemblyPath(typeof(Program).Assembly.Location).GetType(nameof(Peer), true);
    }
    static object Call(Type type, string name, params object[] args) => type.GetMethod(name).Invoke(null, args);
    static int FreePort()
    {
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint).Port;
    }
    static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
    static void Until(string description, Func<bool> done, Action step, int wait = 9000)
    {
        var timer = Stopwatch.StartNew();
        while (!done() && timer.ElapsedMilliseconds < wait) { step(); Thread.Sleep(10); }
        Check(done(), description);
    }
    static void For(int ms, Action step)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < ms) { step(); Thread.Sleep(10); }
    }
    static void Main()
    {
        var host = Copy("Host");
        var join = Copy("Join");
        var id = Guid.NewGuid();
        var token = Guid.NewGuid().ToString("N");
        var port = FreePort();
        var revPort = FreePort();
        while (revPort == port) revPort = FreePort();
        void Both() { Call(host, "Tick"); Call(join, "Tick"); }
        string Remote() => (string)Call(join, "Remote");
        Guid Invitation() => (Guid)Call(join, "Invitation");
        try
        {
            Call(host, "Start", true, port, token, revPort);
            Call(join, "Start", false, port, token, revPort);
            Call(host, "Set", id, "unsupported-map");
            For(700, Both);
            Check(Invitation() == Guid.Empty, "unsupported map does not invite a remote participant");
            Call(host, "Set", id, "class-b");
            For(700, Both);
            Check(Invitation() == Guid.Empty, "unique Class B template 40289 does not invite a remote participant");
            Call(host, "Set", id, "mixed-pack");
            For(700, Both);
            Check(Invitation() == Guid.Empty, "mixed Class A + Class B pack fails closed without inviting");
            Call(host, "Set", id, "turn1;hp80");
            Until("7-actor Class A wild pack delivers authentic invitation on loopback", () => Invitation() == id, Both);
            For(900, Both);
            Check(Remote() == null && !(bool)Call(host, "Accept"), "no remote battle state before guest consent");
            Check(!(bool)Call(join,"Volunteer"), "volunteer requires a currently observed native battle");
            Check((bool)Call(join, "Accept"), "guest explicitly accepts offer");
            Until("first host readback delivered", () => Remote() == "turn1;hp80", Both);
            Check(Call(host,"Descriptor") == null && (bool)Call(join,"Volunteer"), "observation and fighter opt-in independent");
            Until("authenticated volunteer fingerprint matched", () => (string)Call(host,"Descriptor") == "100:" + new string('A',64), Both);
            var first = (int)Call(join, "Deliveries");
            For(900, Both);
            Check((int)Call(join, "Deliveries") == first, "retry of unchanged native readback is idempotent");
            Call(host, "Set", id, "turn2;hp73");
            Until("changed host readback supersedes first", () => Remote() == "turn2;hp73", Both);
            For(1000, () => { Call(host, "Inject", id, "1|stale"); Call(join, "Tick"); });
            Check(Remote() == "turn2;hp73", "authenticated stale application revision ignored");
            var unrelated = Guid.NewGuid();
            For(900, () => { Call(host, "Inject", unrelated, "90|wrong"); Call(join, "Tick"); });
            Check(Remote() == "turn2;hp73", "unrelated encounter rejected");
            Call(host, "Set", id, "oversized");
            Until("oversized payload explicitly clears stale remote view", () => Remote() == null, Both);
            Call(host, "Set", id, "turn3;hp60");
            Until("subsequent representable snapshot recovers", () => Remote() == "turn3;hp60", Both);
            Call(host, "Set", id, "");
            Until("missing native readback clears last observed state", () => Remote() == null, Both);
            Call(host, "Set", id, "turn3;hp60");
            Until("identical readback is republished after unavailable frame", () => Remote() == "turn3;hp60", Both);
            Call(host, "Complete", id, "native;end=Victory");
            For(600, () => Call(host, "Tick"));
            Check((int)Call(join, "DropQueued") > 0, "real queued UDP datagrams discarded after native exit");
            Until("native encounter closure clears invitation and remote state", () => Invitation() == Guid.Empty && Remote() == null, Both);
            Check((string)Call(join, "Terminal") == "native;end=Victory", "retained same-frame native completion retransmitted after drop");
            var next = Guid.NewGuid();
            Call(host, "Set", next, "next;hp50");
            Until("next encounter receives fresh invitation", () => Invitation() == next, Both);
            Check(Call(host,"Descriptor") == null, "fresh encounter has no stale volunteer binding");
            Check(Remote() == null && (bool)Call(join, "Accept"), "consent scoped to individual encounter");
            Until("second encounter readback delivered", () => Remote() == "next;hp50", Both);
            Call(host, "Stop");
            Until("host loss expires guest lease and clears observed state", () => Invitation() == Guid.Empty && Remote() == null,
                () => Call(join, "Tick"));
            Call(host, "Start", true, port, token, revPort);
            Call(host, "Set", next, "restarted;hp40");
            Until("new authenticated connection receives invitation", () => Invitation() == next, Both);
            For(800, Both);
            Check(Remote() == null, "reconnect cannot reuse earlier consent");

            // Stage 3: Symmetric Encounter Authority (Join initiates Class A fight -> Host observes, volunteers, and receives completion)
            Call(host, "Set", Guid.Empty, "");
            Until("host clears authority encounter before reverse test", () => !(bool)Call(host, "IsAuthority") && Invitation() == Guid.Empty, Both);
            var revId = Guid.NewGuid();
            Call(join, "Set", revId, "turn1;hp80");
            Until("reverse direction: Join Class A fight invites Host", () => (Guid)Call(host, "RemoteInvitation") == revId && (bool)Call(join, "IsAuthority"), Both);
            Check((bool)Call(host, "Accept"), "reverse direction: Host accepts Join invitation");
            Until("reverse direction: Host receives Join snapshot", () => (string)Call(host, "Remote") == "turn1;hp80", Both);
            Check((bool)Call(host, "Volunteer"), "reverse direction: Host volunteers fighter to Join");
            Until("reverse direction: Join receives Host volunteer descriptor", () => (string)Call(join, "Descriptor") == "100:" + new string('A', 64), Both);
            Call(join, "Complete", revId, "native;end=Victory");
            Until("reverse direction: Join completion closes Host invitation and delivers terminal state",
                () => (Guid)Call(host, "RemoteInvitation") == Guid.Empty && (string)Call(host, "Terminal") == "native;end=Victory", Both);

            // Stage 3: Tie-break — simultaneous native fights on both peers reject incoming INVITE without disturbing local Authority
            var tieHost = Guid.NewGuid();
            var tieJoin = Guid.NewGuid();
            Call(host, "Set", tieHost, "turn1;hp80");
            Call(join, "Set", tieJoin, "turn2;hp73");
            For(900, Both);
            Check((bool)Call(host, "IsAuthority") && (Guid)Call(host, "RemoteInvitation") == Guid.Empty &&
                  (bool)Call(join, "IsAuthority") && (Guid)Call(join, "RemoteInvitation") == Guid.Empty,
                  "tie-break: simultaneous native encounters reject incoming INVITE and preserve both local authorities");

            // Stage 3 regression (v20): Guest -> Authority (with transient 0-alive-enemy snapshot) -> Guest clean switch
            Call(host, "Set", Guid.Empty, "");
            Call(join, "Set", Guid.Empty, "");
            Until("both peers return to roaming after tie-break",
                () => !(bool)Call(host, "IsAuthority") && !(bool)Call(join, "IsAuthority") &&
                      (Guid)Call(host, "RemoteInvitation") == Guid.Empty && (Guid)Call(join, "RemoteInvitation") == Guid.Empty, Both);
            var joinFight = Guid.NewGuid();
            Call(join, "Set", joinFight, "turn1;hp80");
            Until("Join approves Class A fight before transient snapshot", () => (bool)Call(join, "IsAuthority"), () => Call(join, "Tick"));
            // Transient snapshot with 0 alive enemies before Host receives INVITE must NOT withhold INVITE
            Call(join, "Set", joinFight, "no-alive-enemies");
            Until("v20 Bug 1 fix: approved Class A Join fight keeps INVITE alive across transient 0-alive-enemy snapshot",
                () => (Guid)Call(host, "RemoteInvitation") == joinFight, Both);
            Call(join, "Complete", joinFight, "native;end=Victory");
            Until("Join finishes Authority fight cleanly",
                () => !(bool)Call(join, "IsAuthority") && (Guid)Call(host, "RemoteInvitation") == Guid.Empty, Both);
            var hostNextFight = Guid.NewGuid();
            Call(host, "Set", hostNextFight, "turn1;hp80");
            Until("v20 Guest -> Authority -> Guest switch: Join receives Host next INVITE cleanly",
                () => (Guid)Call(join, "RemoteInvitation") == hostNextFight, Both);

            // Stage 4 + v23: Delivery of cast=[seq,attacker,skill,tx,ty] + end|<terminal>|r4|<rewardJson> over WithdrawalWire
            Check((bool)Call(join, "Accept"), "Stage 4: Join accepts Host encounter before reward completion");
            Until("Stage 4: Join receives Host snapshot", () => (string)Call(join, "Remote") == "turn1;hp80", Both);
            Call(host, "Set", hostNextFight, "cast1;hp60");
            var fxWatch = Stopwatch.StartNew();
            Until("v28+v30: RemoteState delivers native fx relay promptly over WithdrawalWire",
                () => (string)Call(join, "Remote") == "cast1;hp60" &&
                      ((string)Call(join, "RemoteRaw"))?.Contains("\"cast\":[1,-1,40201,8,3]", StringComparison.Ordinal) == true &&
                      ((string)Call(join, "RemoteRaw"))?.Contains("\"fx\":[[1,2,-1,\"Scoundrel Fist\"", StringComparison.Ordinal) == true, Both);
            Check(fxWatch.ElapsedMilliseconds < 1000, $"v30 low-latency fx snapshot delivered in {fxWatch.ElapsedMilliseconds}ms (<1000ms)");
            string r4WireJson = $$"""{"e":"{{hostNextFight:N}}","rmap":1400,"bexp":180,"lexp":25,"items":[[10101,2]],"cur":[[0,50]],"kills":[[30009,18,12]],"kexp":[[40201,35],[40202,20]],"morals":["BattleWinCourage"],"ghp":77,"gep":410}""";
            string sampleW2 = (string)Call(join, "MakeSampleW2");
            Call(join, "SetWildLoadout", sampleW2);
            Check((bool)Call(join, "Volunteer"), "v24: Join volunteers with W2 full character loadout");
            Until("v24: Host receives full W2 loadout over WithdrawalWire",
                () => (string)Call(host, "Loadout") == sampleW2, Both);
            Call(join, "SetWildLoadout", "");
            Call(host, "CompleteWithRewards", hostNextFight, "native;end=Win", r4WireJson);
            Until("Stage 4 + v24: Final delivers terminal state + r4 reward JSON with ghp/gep over WithdrawalWire",
                () => (Guid)Call(join, "RemoteInvitation") == Guid.Empty &&
                      (Guid)Call(join, "CompletedEncounter") == hostNextFight &&
                      (string)Call(join, "Terminal") == "native;end=Win" &&
                      (string)Call(join, "Rewards") == r4WireJson, Both);
            // Allow retransmits of Final on the wire; receiver must ignore duplicate Final cleanly without corrupting state
            For(500, Both);
            Check((Guid)Call(join, "CompletedEncounter") == hostNextFight &&
                  (string)Call(join, "Rewards") == r4WireJson,
                  "Stage 4: Final retransmits preserve single completed encounter and r4 payload cleanly");

            // v37: Non-1400 standard roaming map (rmap=2001, generic bandit 31001) invites and delivers snapshot cleanly
            var cityEnc = Guid.NewGuid();
            Call(host, "Set", cityEnc, "city-bandit");
            Until("v37: non-1400 standard roaming map (rmap=2001) delivers invitation cleanly", () => Invitation() == cityEnc, Both);
            Check((bool)Call(join, "Accept"), "v37: Join accepts rmap=2001 invitation");
            Until("v37: Join receives rmap=2001 snapshot cleanly", () => Remote() == "city-bandit", Both);

            // v40: Strict same-map battle join gate blocks invitation when peer is on a different map (1400 vs 2001)
            Call(host, "Complete", cityEnc, "native;end=Win");
            Until("v40: Host clears city encounter before cross-map gate test", () => Invitation() == Guid.Empty, Both);
            Call(host, "SetSameMapPeer", 1400);
            var crossMapEnc = Guid.NewGuid();
            Call(host, "Set", crossMapEnc, "city-bandit");
            For(700, Both);
            Check(Invitation() == Guid.Empty, "v40: initiator does NOT send battle invite when peer is on a different map (1400 vs 2001)");
            Call(host, "SetSameMapPeer", 2001);
            Until("v40: initiator invites cleanly once peer is on the exact same map (2001)", () => Invitation() == crossMapEnc, Both);
            Call(host, "SetSameMapPeer", new object[] { null });

            // v42: Full symmetric BattleRuntime in LanVpn mode (Host binds both ports on 0.0.0.0, Join dials outbound)
            Call(host, "Stop");
            Call(join, "Stop");
            int lanFwd = FreePort();
            int lanRev = FreePort();
            while (lanRev == lanFwd) lanRev = FreePort();
            const string lanSecret = "runtime-lan-vpn-secret-2026";
            Call(host, "StartLan", true, lanFwd, token, lanSecret, lanRev);
            Call(join, "StartLan", false, lanFwd, token, lanSecret, lanRev);
            var lanEnc1 = Guid.NewGuid();
            Call(host, "Set", lanEnc1, "turn1;hp80");
            Until("v42: LanVpn Host->Join encounter delivers invitation", () => Invitation() == lanEnc1, Both);
            Check((bool)Call(join, "Accept"), "v42: LanVpn Join accepts Host invitation");
            Until("v42: LanVpn Join receives Host snapshot", () => Remote() == "turn1;hp80", Both);
            Call(host, "Complete", lanEnc1, "native;end=Win");
            Until("v42: LanVpn Host->Join encounter closes cleanly", () => Invitation() == Guid.Empty && !(bool)Call(host, "IsAuthority"), Both);

            var lanEnc2 = Guid.NewGuid();
            Call(join, "Set", lanEnc2, "turn1;hp80");
            Until("v42: LanVpn reverse Join->Host encounter delivers invitation with zero open ports on Join",
                () => (Guid)Call(host, "RemoteInvitation") == lanEnc2 && (bool)Call(join, "IsAuthority"), Both);
            Check((bool)Call(host, "Accept"), "v42: LanVpn Host accepts Join reverse invitation");
            Until("v42: LanVpn Host receives Join snapshot over reverse dial-in channel",
                () => (string)Call(host, "Remote") == "turn1;hp80", Both);
        }
        finally { Call(host, "Stop"); Call(join, "Stop"); }

    }
}
