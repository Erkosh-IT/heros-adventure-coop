using System.Net;
using System.Net.Sockets;
using HerosAdventureCoop.Stash;

class Program
{
    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static UdpClient Bound() => new(new IPEndPoint(IPAddress.Loopback, 0));
    static IPEndPoint Local(UdpClient socket) => (IPEndPoint)socket.Client.LocalEndPoint!;

    static void Main()
    {
        using var relay = Bound();
        IPEndPoint authority;
        using (var probe = Bound()) authority = Local(probe);
        var session = Guid.NewGuid();
        var campaign = Guid.NewGuid();
        var receipt = Guid.NewGuid();
        const string token = "00112233445566778899aabbccddeeff";
        using var host = new WithdrawalWire(true, "127.0.0.1", authority.Port, token, campaign);
        using var join = new WithdrawalWire(false, "127.0.0.1", Local(relay).Port, token, campaign);
        int legacyPort;
        using(var probe=Bound())legacyPort=Local(probe).Port;
        var stockSnapshot=new StashSnapshot(campaign,2,new[]{new StashItem(23204,1)});
        using(var legacyHost=new StashLink(true,"127.0.0.1",legacyPort,token,campaign,stockSnapshot))
        using(var legacyJoin=new StashLink(false,"127.0.0.1",legacyPort,token,campaign))
        {
            long deadline=Environment.TickCount64+7000;
            while((!legacyHost.View.Connected||!legacyJoin.View.Connected)&&Environment.TickCount64<deadline)Thread.Sleep(10);
            Check(legacyHost.View.Connected&&legacyJoin.View.Connected&&legacyJoin.View.Snapshot.Revision==2
                &&legacyJoin.View.Snapshot.Items.Single().Quantity==1,"original 0.9.5 loopback stash remains readable");
            var oldSession=legacyHost.View.Session;
            host.Tick(oldSession);
            using var sender=Bound();
            byte[] old=StashWire.Encode(campaign,StashWire.Key(token,campaign),new StashFrame(StashMessage.Read,Guid.NewGuid(),oldSession,1));
            long initial=host.Rejected;
            sender.Send(old,old.Length,authority);
            while(host.Rejected==initial&&Environment.TickCount64<deadline){host.Tick(oldSession);Thread.Sleep(3);}
            Check(host.Rejected>initial&&!host.Ready&&!host.TryRead(out _),"authenticated 0.9.5 read cannot negotiate or deliver withdrawal");
        }
        var guest = new IPEndPoint(IPAddress.Any, 0);
        var emptyPeer = new IPEndPoint(IPAddress.Any, 0);
        byte[] proof = null, request = null;
        bool dropRequest = true, dropFinal = true, dropWelcome = true;
        void Step()
        {
            host.Tick(session);
            join.Tick(session);
            for (int i=0; i<20 && relay.Client.Poll(0, SelectMode.SelectRead); i++)
            {
                byte[] packet=relay.Receive(ref emptyPeer);
                bool fromHost=authority.Equals(emptyPeer);
                if (!fromHost) guest=emptyPeer;
                var target=fromHost?guest:authority;
                var verb=(WithdrawalVerb)packet[5];
                if (verb==WithdrawalVerb.Request) request=packet;
                if (verb==WithdrawalVerb.Proof) proof=packet;
                if (verb==WithdrawalVerb.Welcome && dropWelcome) {dropWelcome=false;continue;}
                if (verb==WithdrawalVerb.Request && dropRequest) {dropRequest=false;continue;}
                if (verb==WithdrawalVerb.Final && dropFinal) {dropFinal=false;continue;}
                relay.Send(packet,packet.Length,target);
            }
            Thread.Sleep(5);
        }
        void Until(Func<bool> done)
        {
            long limit=Environment.TickCount64+9000;
            while(!done())
            {
                if(Environment.TickCount64>=limit)throw new TimeoutException();
                Step();
            }
        }
        bool Message(WithdrawalWire receiver, WithdrawalVerb verb, string expected)
            => receiver.TryRead(out var m) && m.Receipt==receipt && m.Verb==verb && m.Payload==expected;

        host.Tick(session);
        Check(!host.Ready,"legacy peer without withdrawal handshake has no write capability");
        bool denied=false;
        try {host.Set(WithdrawalVerb.Permit, receipt, "test");} catch(InvalidOperationException){denied=true;}
        Check(denied,"unnegotiated publication refused");
        foreach (bool wrongToken in new[]{true,false})
        {
            using var impostor=new WithdrawalWire(false,"127.0.0.1",authority.Port,
                wrongToken?"00112233445566778899aabbccddee00":token,wrongToken?campaign:Guid.NewGuid());
            long previous=host.Rejected;
            impostor.Tick(session);
            long deadline=Environment.TickCount64+2000;
            while(host.Rejected==previous&&Environment.TickCount64<deadline){host.Tick(session);Thread.Sleep(2);}
            Check(host.Rejected>previous&&!impostor.Ready&&!host.Ready,wrongToken?"other token cannot negotiate":"other campaign cannot negotiate");
        }
        Until(()=>host.Ready && join.Ready);
        Check(!dropWelcome,"lost handshake retried over real loopback");
        denied=false;
        try {join.Set(WithdrawalVerb.Permit, receipt, "");} catch(InvalidOperationException){denied=true;}
        Check(denied,"Join cannot publish Host grant");
        join.Set(WithdrawalVerb.Request,receipt,"join;item=23204;qty=1");
        Until(()=>Message(host,WithdrawalVerb.Request,"join;item=23204;qty=1"));
        Check(!dropRequest,"lost request retried with immutable receipt");
        join.Clear();
        long rejected=host.Rejected;
        relay.Send(request!,request!.Length,authority);
        Until(()=>host.Rejected>rejected);
        Check(!host.TryRead(out _),"same-session replay rejected before delivery");
        var bad=(byte[])request.Clone();
        bad[99]^=1;
        rejected=host.Rejected;
        relay.Send(bad,bad.Length,authority);
        Until(()=>host.Rejected>rejected);
        Check(!host.TryRead(out _),"modified payload rejected");
        using (var stranger=Bound())
        {
            rejected=host.Rejected;
            stranger.Send(request,request.Length,authority);
            Until(()=>host.Rejected>rejected);
            Check(!host.TryRead(out _),"different source endpoint refused");
        }
        host.Set(WithdrawalVerb.Permit,receipt,"joined-checkpoint");
        Until(()=>Message(join,WithdrawalVerb.Permit,"joined-checkpoint"));
        host.Clear();
        join.Set(WithdrawalVerb.Proof,receipt,"saved-in-fresh-process");
        Until(()=>Message(host,WithdrawalVerb.Proof,"saved-in-fresh-process"));
        join.Clear();
        host.Set(WithdrawalVerb.Final,receipt,"revision=4");
        Until(()=>Message(join,WithdrawalVerb.Final,"revision=4"));
        Check(!dropFinal,"lost final acknowledgment retried");
        session=Guid.Empty;
        Step();
        Check(!host.Ready && !join.Ready && !join.TryRead(out _),"read session disconnect clears capability and pending delivery");
        session=Guid.NewGuid();
        Until(()=>host.Ready&&join.Ready);
        rejected=host.Rejected;
        relay.Send(proof!,proof!.Length,authority);
        Until(()=>host.Rejected>rejected);
        Check(!host.TryRead(out _),"prior session proof refused after reconnect");
        Check(!join.TryRead(out _),"terminal publication cleared after reconnect");
        // A caller must recognize durable receipts on retried (fresh-sequence) command packets.
        join.Set(WithdrawalVerb.Request,receipt,"same-command");
        Until(()=>Message(host,WithdrawalVerb.Request,"same-command"));
        Until(()=>Message(host,WithdrawalVerb.Request,"same-command"));
        Check(true,"retry with newer sequence preserves transaction identity");

        // v42: LanVpn mode (0.0.0.0 Host listener + outbound Join dialer) with sharedSecret HMAC & reverse-authority punch
        {
            int fwdLanPort, revLanPort;
            using (var p1 = new UdpClient(new IPEndPoint(IPAddress.Any, 0))) fwdLanPort = Local(p1).Port;
            using (var p2 = new UdpClient(new IPEndPoint(IPAddress.Any, 0))) revLanPort = Local(p2).Port;
            while (revLanPort == fwdLanPort)
            {
                using var p3 = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
                revLanPort = Local(p3).Port;
            }
            const string lanSecret = "lan-vpn-test-shared-secret-2026";
            const string badSecret = "wrong-secret-at-least-sixteen!!";
            var lanSession = Guid.NewGuid();
            var lanCampaign = Guid.NewGuid();
            var lanReceipt = Guid.NewGuid();

            using var lanHostFwd = new WithdrawalWire(true, "127.0.0.1", fwdLanPort, token, lanCampaign,
                allowNonLoopback: true, bindIpv4: "0.0.0.0", listenOverride: true, sharedSecret: lanSecret);
            using (var badJoin = new WithdrawalWire(false, "127.0.0.1", fwdLanPort, token, lanCampaign,
                allowNonLoopback: true, bindIpv4: "0.0.0.0", listenOverride: false, sharedSecret: badSecret))
            {
                long prevRej = lanHostFwd.Rejected;
                long dl = Environment.TickCount64 + 1500;
                while (lanHostFwd.Rejected == prevRej && Environment.TickCount64 < dl)
                {
                    badJoin.Tick(lanSession);
                    lanHostFwd.Tick(lanSession);
                    Thread.Sleep(5);
                }
                Check(lanHostFwd.Rejected > prevRej && !lanHostFwd.Ready && !badJoin.Ready,
                    "v42 WithdrawalWire rejects peer with mismatched sharedSecret");
            }

            using var lanJoinFwd = new WithdrawalWire(false, "127.0.0.1", fwdLanPort, token, lanCampaign,
                allowNonLoopback: true, bindIpv4: "0.0.0.0", listenOverride: false, sharedSecret: lanSecret);
            // Reverse channel: Host PC still listens (listenOverride: true), while Join PC is Channel Authority (host: true, listenOverride: false)!
            using var lanHostRev = new WithdrawalWire(false, "127.0.0.1", revLanPort, token, lanCampaign,
                allowNonLoopback: true, bindIpv4: "0.0.0.0", listenOverride: true, sharedSecret: lanSecret);
            using var lanJoinRev = new WithdrawalWire(true, "127.0.0.1", revLanPort, token, lanCampaign,
                allowNonLoopback: true, bindIpv4: "0.0.0.0", listenOverride: false, sharedSecret: lanSecret);

            long lanLimit = Environment.TickCount64 + 6000;
            while ((!lanHostFwd.Ready || !lanJoinFwd.Ready || !lanHostRev.Ready || !lanJoinRev.Ready) && Environment.TickCount64 < lanLimit)
            {
                lanHostFwd.Tick(lanSession);
                lanJoinFwd.Tick(lanSession);
                lanHostRev.Tick(lanSession);
                lanJoinRev.Tick(lanSession);
                Thread.Sleep(5);
            }
            Check(lanHostFwd.Ready && lanJoinFwd.Ready && lanHostRev.Ready && lanJoinRev.Ready,
                "v42 WithdrawalWire negotiates both forward and reverse-authority channels with all ports bound on Host");

            lanJoinRev.Set(WithdrawalVerb.Permit, lanReceipt, "join-authority-snapshot");
            bool gotRevPermit = false;
            lanLimit = Environment.TickCount64 + 4000;
            while (!gotRevPermit && Environment.TickCount64 < lanLimit)
            {
                lanJoinRev.Tick(lanSession);
                lanHostRev.Tick(lanSession);
                if (lanHostRev.TryRead(out var msg) && msg.Verb == WithdrawalVerb.Permit && msg.Payload == "join-authority-snapshot")
                    gotRevPermit = true;
                else Thread.Sleep(5);
            }
            Check(gotRevPermit, "v42 reverse-authority channel delivers Join Permit to Host listener cleanly");
        }
    }
}
