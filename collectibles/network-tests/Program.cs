using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using HerosAdventureCoop.Net;
using HerosAdventureCoop.NetworkTests;

internal static class PickupTests
{
    private const string Ip="127.0.0.1";
    private static readonly string token=Guid.NewGuid().ToString("N");
    private static readonly PickupTarget target=new(1301,11,23204,2,2,2,0,2,PickupTarget.CampaignId(token));
    private static int passed;
    private static void Need(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    private static void Pass(string what){Console.WriteLine("PASS "+what);++passed;}
    private static int Port(){using var u=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));return ((IPEndPoint)u.Client.LocalEndPoint!).Port;}

    // An in-memory stand-in for each role's durable native/journal readbacks.
    // The same object outlives a restarted test link, like the profile on disk.
    private sealed class Store(int actor,PickupTarget? catalogEntry=null):IPickupAuthority
    {
        private long Receipt=>7352194801341L+Object.Building;
        private PickupTarget Object=>catalogEntry??target;
        internal PickupRecord Claim=PickupRecord.Free;
        internal bool Intent,Picked,Blocked;
        internal int Count=7,Reservations,Grants,Marks,Audits;
        public PickupRecord? ReadHost()=>Claim;
        public PickupRecord? Reserve(int who,long requestId,GridPosition local,GridPosition remote)
        {
            Need(actor==0 && Claim==PickupRecord.Free && requestId>0 && Object.InReach(who==0?local:remote),"invalid reserve callback");
            Reservations++;Claim=new PickupRecord(PickupPhase.Reserved,who,Receipt);
            return Claim;
        }
        public bool GrantOnce(PickupRecord claim,GridPosition local,GridPosition remote)
        {
            Need(claim.Winner==actor && claim.Receipt==Receipt && remote.Map==Object.Map,"invalid winning recipient");
            if(claim.Phase==PickupPhase.Collected){Audits++;return Picked && Grants==1;}
            if(Blocked || !Intent)return false;
            if(Picked)return Grants==1;
            Need(Object.InReach(local) && claim.Phase==PickupPhase.Reserved && Grants==0,"unsafe grant");
            Picked=true;Count+=Object.Quantity;Grants++;return true;
        }
        public bool Confirm(PickupRecord claim)
        {
            Need(actor==0&&Claim==claim&&claim.Phase==PickupPhase.Reserved,"commit before reservation");
            Claim=claim with{Phase=PickupPhase.Collected};return true;
        }
        public bool MarkEmptyOnce(PickupRecord claim)
        {
            Need(claim.Winner!=actor && claim.Phase==PickupPhase.Collected && Grants==0,"premature loser mutation");
            if(Blocked)return false;
            if(!Picked){Picked=true;Marks++;}return true;
        }
    }
    private sealed class Pair
    {
        internal readonly Stopwatch Clock=Stopwatch.StartNew();
        internal readonly Store H=new(0),J=new(1);
        internal PickupChannel Host,Join;
        internal GridPosition HP=new(1301,2,3,0),JP=new(1301,3,2,0);
        internal bool HR=true,JR=true;
        internal long HE=1,JE=1;
        internal string Session="s1";
        internal Pair(){Host=New(true);Join=New(false);Beat(4);}
        internal PickupChannel New(bool host)=>new(host,target,Clock);
        internal void Publish(){Host.Position(HP,HE,Clock.ElapsedMilliseconds);Join.Position(JP,JE,Clock.ElapsedMilliseconds);}
        internal PickupFrame? Report()=>Join.ToSend(Session,HE,JE);
        internal PickupFrame? Snapshot()=>Host.ToSend(Session,HE,JE);
        internal void ToHost(PickupFrame? f)=>Host.Receive(Session,HE,JE,HE,JP,f,Clock.ElapsedMilliseconds);
        internal void ToJoin(PickupFrame? f)=>Join.Receive(Session,HE,JE,JE,HP,f,Clock.ElapsedMilliseconds);
        internal void HTick()=>Host.Pump(HR,H);
        internal void JTick()=>Join.Pump(JR,J);
        internal void Beat(int count=1){for(int i=0;i<count;i++){Publish();ToHost(Report());HTick();ToJoin(Snapshot());JTick();}}
        internal bool Click(int actor)
        {
            var journal=actor==0?H:J;journal.Intent=true;
            return (actor==0?Host:Join).TryRequest();
        }
        internal void Restart(){Host.Lost();Join.Lost();Host=New(true);Join=New(false);Session=Guid.NewGuid().ToString("N");}
        internal void Done(int who)
        {
            var winner=who==0?H:J;var loser=who==0?J:H;
            Need(H.Claim.Phase==PickupPhase.Collected && H.Claim.Winner==who && H.Reservations==1&&
                winner.Count==9&&loser.Count==7&&winner.Grants==1&&loser.Grants==0&&winner.Marks==0&&loser.Marks==1&&
                winner.Picked&&loser.Picked,"ledger or independently applied effects diverged");
        }
    }

    private static void Arrival(int first)
    {
        var p=new Pair();
        if(first==0){Need(p.Click(0)&&p.Click(1),"failed to queue simultaneous");p.ToHost(p.Report());}
        else{Need(p.Click(1),"guest request");p.ToHost(p.Report());Need(p.Click(0),"host request");}
        p.Beat(4);p.Done(first);
        Need(!p.Click(0)&&!p.Click(1),"a collected stove accepted another claim");
        p.Beat(3);p.Done(first);
        Pass($"simultaneous personalized requests: host arrival order chooses actor {first} exactly once");
    }

    private static void Delivery()
    {
        var p=new Pair();
        Need(p.Click(1),"guest click");
        var request=p.Report()!.Value;
        p.ToHost(null);p.HTick();
        Need(p.H.Claim==PickupRecord.Free && p.Report()==request,"dropped intent mutated or changed ID");
        p.ToHost(request);p.HTick();var reservation=p.Snapshot()!.Value;
        p.ToHost(request);p.HTick();
        Need(p.H.Reservations==1&&p.H.Claim.Phase==PickupPhase.Reserved&&!p.J.Picked&&!p.H.Picked,"lost authorization mutated loser");
        p.ToJoin(reservation);p.JTick();var proof=p.Report()!.Value;
        Need(p.J.Grants==1&&proof.L==1&&proof.G==p.H.Claim.Receipt,"winner never produced receipt");
        p.ToHost(null);p.HTick();p.ToJoin(reservation);p.JTick();
        Need(p.J.Grants==1&&!p.H.Picked&&p.H.Claim.Phase==PickupPhase.Reserved,"lost receipt was assumed delivered");
        p.ToHost(proof with{W=0});p.HTick();
        p.ToHost(proof with{G=proof.G+1});p.HTick();
        p.ToHost(proof with{B=12});p.HTick();
        Need(p.H.Claim.Phase==PickupPhase.Reserved&&!p.H.Picked,"forged winner, target or transaction committed");
        p.ToHost(proof);p.HTick();var commit=p.Snapshot()!.Value;
        p.ToJoin(commit);p.JTick();p.ToJoin(reservation);p.JTick();
        Need(p.Join.KnownState==null,"regressed snapshot remained authorized");
        p.Beat(3);p.Done(1);
        Pass("lost intent/authorization/winner receipt, forged proof, duplicate state and stale phase");
    }

    private static void Restart(bool alreadyGranted)
    {
        var p=new Pair();Need(p.Click(1),"guest click");p.ToHost(p.Report());p.HTick();
        var receipt=p.H.Claim.Receipt;
        if(alreadyGranted){p.ToJoin(p.Snapshot());p.JTick();}
        Need(p.H.Claim.Phase==PickupPhase.Reserved&&!p.H.Picked,"unexpected prereconnect commit");
        p.Restart();p.Beat(6);p.Done(1);
        Need(p.H.Claim.Receipt==receipt,"new transaction after restart");
        p.Restart();p.Beat(6);p.Done(1);Need(p.J.Audits>0,"collected winner never reattested");
        Pass("restart "+(alreadyGranted?"after local grant before winner ACK":"before winner grant")+" resumes persisted receipt and audits committed state");
    }

    private static void MapAndRange()
    {
        var p=new Pair();p.JR=false;p.Beat(2);
        Need(!p.Click(0)&&!p.Click(1),"unready peer could reserve");
        p.JR=true;p.Beat(2);
        Need(p.Click(1),"guest click");var old=p.Report();p.ToHost(old);
        p.HP=p.HP with{Map=1400};++p.HE;p.Publish();p.HTick();
        Need(!p.Host.Negotiated && p.H.Reservations==0,"old epoch committed after map exit");
        p.HP=p.HP with{Map=1301};++p.HE;p.Beat(4);
        p.JP=p.JP with{X=50};p.Beat(2);Need(!p.Click(1),"distant cell authorized");
        p.ToHost(old);p.HTick();Need(p.H.Reservations==0,"spoofed nearby old intent used current distant peer");
        ++p.JE;p.JP=p.JP with{X=3};p.Beat(4);
        Need(p.Click(1),"near click failed");p.ToHost(p.Report());p.HTick();p.ToJoin(p.Snapshot());
        p.JP=p.JP with{X=50};p.Publish();p.JTick();Need(!p.J.Picked,"recipient granted outside reach");
        p.JP=p.JP with{X=3};p.Beat(4);p.Done(1);
        Pass("native readiness, out-of-range report, pending map epoch cancellation and safe recipient return");
    }

    private static void Deferred()
    {
        var p=new Pair();p.H.Blocked=true;p.J.Blocked=true;
        Need(p.Click(0),"host local click");p.Beat(2);
        Need(p.H.Claim.Phase==PickupPhase.Reserved && !p.J.Picked && p.H.Grants==0,"blocked winner paid loser");
        p.H.Blocked=false;
        Need(p.Click(0),"genuine repeat click did not refresh reserved winner context");p.Beat(3);
        Need(p.H.Claim.Phase==PickupPhase.Collected && p.H.Grants==1 && !p.J.Picked,"deferred loser callback duplicated a grant");
        p.J.Blocked=false;Thread.Sleep(325);p.Beat(2);p.Done(0);
        p.Restart();p.H.Picked=false;p.Beat(4);
        Need(!p.H.Picked && p.H.Grants==1 && p.H.Audits>0 && p.H.Claim.Phase==PickupPhase.Collected,
            "old saved winner received a second payment after committed-state verification");
        Pass("deferred winner context and loser mark retry; older winner save is quarantined without a second grant");
    }

    private static void Sockets()
    {
        int port=Port();using var relay=new LoopbackRelay(port);
        using var h=new DiamondLink(true,Ip,port,token,new PickupSet(target));
        using var j=new DiamondLink(false,Ip,relay.Port,token,new PickupSet(target));
        var host=new Store(0);var join=new Store(1){Intent=true};
        void Tick(){
            h.Publish(1301,2,3,0);j.Publish(1301,3,2,0);
            h.Door!.For(target.Map,target.Building).Pump(true,host);j.Door!.For(target.Map,target.Building).Pump(true,join);
            Need(h.Fault==null&&j.Fault==null,"UDP worker failed");
        }
        relay.Until(()=>{Tick();return j.Door!.For(target.Map,target.Building).TryRequest();},"negotiation failed");
        byte[]? original=null;
        relay.Until(()=>{Tick();if(relay.LastToHost is byte[] f && JsonSerializer.Deserialize<Packet>(f).D is {I:1})original=f;
            return host.Picked && join.Picked && original!=null;},"no native fixture convergence");
        relay.ToHost(original!);relay.During(350,Tick);
        Need(host.Marks==1&&join.Grants==1&&host.Count==7&&join.Count==9&&
            h.TryGetRemote(1301,out var peer)&&peer.X==3&&j.TryGetRemote(1301,out var other)&&other.X==2,"UDP replay duplicated or movement regressed");
        Pass("real UDP with negotiated stove, wire replay, independent actor observations and single grant");
    }

    private static void Legacy(string path,bool oldHost,bool pickupRelease)
    {
        string pin=pickupRelease ? "2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64" : "6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20";
        const BindingFlags members=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        var bytes=File.ReadAllBytes(path);Need(Convert.ToHexString(SHA256.HashData(bytes))==pin,"legacy release pin");
        var type=Assembly.Load(bytes).GetType("HerosAdventureCoop.Net.DiamondLink",true)!;
        int port=Port();
        object?[] oldArgs=[oldHost,Ip,port,token];
        if(pickupRelease){
            var oldTarget=type.Assembly.GetType("HerosAdventureCoop.Net.PickupTarget",true)!;
            var stove=Activator.CreateInstance(oldTarget,members,null,[1301,11,23204,2,2,2,0,2,target.Campaign],null);
            oldArgs=[oldHost,Ip,port,token,stove];
        }
        using var legacy=(IDisposable)Activator.CreateInstance(type,members,null,oldArgs,null)!;
        using var current=new DiamondLink(!oldHost,Ip,port,token,new PickupSet(target));
        var publish=type.GetMethod("Publish",members)!;var remote=type.GetMethod("TryGetRemote",members)!;
        var timer=Stopwatch.StartNew();bool seen=false;
        do{
            publish.Invoke(legacy,[1301,1,2,0]);current.Publish(1301,2,3,0);
            object?[] args=[1301,null];
            seen=(bool)remote.Invoke(legacy,args)!&&current.TryGetRemote(1301,out var g)&&g.X==1;
            if(!seen)Thread.Sleep(20);
        }while(!seen&&timer.ElapsedMilliseconds<8000);
        Need(seen&&!current.Door!.For(target.Map,target.Building).Negotiated&&!current.Door!.For(target.Map,target.Building).TryRequest(),"legacy peer authorized an award or lost positions");
        if(pickupRelease){
            var oldChannel=type.GetProperty("Door",members)!.GetValue(legacy)!;
            Need(!(bool)oldChannel.GetType().GetProperty("Negotiated",members)!.GetValue(oldChannel)!,"old stove incorrectly negotiated");
        }
        Pass("actual pinned "+(pickupRelease?"0.9.0 with stock pickup enabled ":"0.8.0 ")+(oldHost?"Host":"Join")+" retains v2 positions, no shared pickup capability");
    }

    private static void MismatchedCampaign()
    {
        int port=Port();using var h=new DiamondLink(true,Ip,port,token,new PickupSet(target));
        var different=target with{Campaign=PickupTarget.CampaignId(Guid.NewGuid().ToString("N"))};
        using var j=new DiamondLink(false,Ip,port,token,new PickupSet(different));
        var clock=Stopwatch.StartNew();bool seen=false;
        do{
            h.Publish(1301,2,3,0);j.Publish(1301,3,2,0);
            seen=h.TryGetRemote(1301,out _) && j.TryGetRemote(1301,out _);
            if(!seen)Thread.Sleep(15);
        }while(!seen&&clock.ElapsedMilliseconds<8000);
        Need(seen&&!h.Door!.For(target.Map,target.Building).Negotiated&&!j.Door!.For(target.Map,target.Building).Negotiated,"different campaigns negotiated a shared award");
        Pass("two enabled clients with different persistent campaign bindings exchange positions only");
    }

    private static void CatalogIdentity()
    {
        var b=target with{Building=12,Quantity=1};
        var set=new PickupSet(target,b);
        Need(set.Capability==new PickupSet(b,target).Capability,"catalog order changed identity");
        Need(set.Capability!=new PickupSet(target,b with{Quantity=2}).Capability,"reward change not negotiated");
        Need(set.Capability!=new PickupSet(target,b with{X=b.X+1}).Capability,"placement change not negotiated");
        Need(set.Capability!=new PickupSet(b).Capability,"missing member not negotiated");
        bool refused=false;
        try{_ = new PickupSet(target,target with{Item=1});}catch(ArgumentException){refused=true;}
        Need(refused,"one building ID resolved to conflicting rewards");
        Pass("catalog digest covers every object, position and reward; conflicting keys rejected");
    }

    private static void MultiObject()
    {
        // Artificial catalog entries deliberately place two objects side by side on the same map
        // and reuse a building ID on another map. These are transport fixtures only.
        var b=target with{Building=12,X=4,Item=101,Quantity=3};
        var c=b with{Map=1400,Building=target.Building,X=2,Item=102,Quantity=1};
        PickupTarget[] entries=[target,b,c];
        var catalog=new PickupSet(entries);
        var clock=Stopwatch.StartNew();
        var host=new PickupRouter(true,catalog,clock);
        var join=new PickupRouter(false,catalog,clock);
        var hs=entries.Select(t=>new Store(0,t){Intent=true}).ToArray();
        var js=entries.Select(t=>new Store(1,t){Intent=true}).ToArray();
        int map=1301;long epoch=1;string nonce="camp1";
        var p=new GridPosition(map,3,2,0);
        PickupFrame? stale=null;
        int drops=0;
        void Beat(){
            var now=clock.ElapsedMilliseconds;
            host.Position(p,epoch,now);join.Position(p,epoch,now);
            var report=join.ToSend(nonce,epoch,epoch);
            if(report is {I:>0,P:0} && stale==null)stale=report;
            if(report is {I:>0,P:0} && drops++==0)report=null;
            host.Receive(nonce,epoch,epoch,epoch,p,report,now);
            for(int i=0;i<entries.Length;i++)host.For(entries[i].Map,entries[i].Building).Pump(true,hs[i]);
            var snap=host.ToSend(nonce,epoch,epoch);
            join.Receive(nonce,epoch,epoch,epoch,p,snap,now);
            for(int i=0;i<entries.Length;i++)join.For(entries[i].Map,entries[i].Building).Pump(true,js[i]);
        }
        void Beats(int n){for(int i=0;i<n;i++)Beat();}
        Beats(10);
        Need(!join.For(c.Map,c.Building).TryRequest(),"off-map building ID collision");
        // A spoofed out-of-catalog or reward-substituted request cannot be dispatched.
        var bad=new PickupFrame(map,9876,b.Item,b.Quantity,0,-1,0,1,0,true,0,0);
        host.Receive(nonce,epoch,epoch,epoch,p,bad,clock.ElapsedMilliseconds);
        host.Receive(nonce,epoch,epoch,epoch,p,bad with{B=b.Building,T=target.Item},clock.ElapsedMilliseconds);
        Beats(6);
        Need(hs.All(s=>s.Reservations==0),"unknown object or item reserved");
        Need(join.For(b.Map,b.Building).TryRequest(),"second registered same-map item never became ready");
        Beats(16);
        Need(stale.HasValue&&drops>=2&&hs[1].Count==7&&js[1].Count==10&&hs[1].Marks==1&&js[1].Grants==1,
            "dropped second-object request did not recover");
        Need(!hs[0].Picked&&!js[0].Picked&&!hs[2].Picked&&!js[2].Picked,"claim affected neighbor/other map");
        host.Receive(nonce,epoch,epoch,epoch,p,stale,clock.ElapsedMilliseconds);
        Need(host.For(target.Map,target.Building).TryRequest(),"neighboring object did not remain available");
        Beats(16);
        Need(hs[0].Count==9&&js[0].Count==7&&js[0].Marks==1&&hs[0].Grants==1,"first object or winner inventory confused");
        Need(hs[1].Reservations==1&&js[1].Grants==1,"replayed claim duplicated second object");
        ++epoch;map=1400;p=p with{Map=map};
        Beats(8);
        host.Receive(nonce,epoch,epoch,epoch,p,stale,clock.ElapsedMilliseconds);
        Beats(6);
        Need(hs[2].Reservations==0 && !host.For(target.Map,target.Building).TryRequest(),"previous map addressed current building");
        Need(join.For(c.Map,c.Building).TryRequest(),"new map object not available");
        Beats(12);
        Need(hs[2].Count==7&&js[2].Count==8&&hs[2].Marks==1&&js[2].Grants==1,"new map transaction failed");
        host.Lost();join.Lost();nonce="camp2";++epoch;p=p with{Map=1301};
        Beats(20);
        Need(hs[0].Audits>0&&js[1].Audits>0&&hs.All(s=>s.Reservations==1)&&
            !join.For(b.Map,b.Building).TryRequest()&&!host.For(target.Map,target.Building).TryRequest(),
            "reconnect did not confirm independent receipts");
        Pass("same-map object fairness and isolation, cross-map ID reuse, unknown reward, dropped and stale request, reconnect");
    }

    private static void Shape()
    {
        var f=new PickupFrame(1301,11,23204,2,2,1,long.MaxValue,long.MaxValue,1,true,long.MaxValue,2);
        var p=new Packet(2,token,4,token,token,0,long.MaxValue,long.MaxValue,long.MaxValue,
            new GridPosition(1301,short.MinValue,short.MinValue,short.MinValue),null,f);
        int length=UdpWire.Encode(p).Length;Need(length<=512,"frame too large");
        using var malformed=JsonDocument.Parse("""{"M":1301,"B":11,"T":23204,"Q":2,"P":0,"W":-1,"R":0,"I":0,"A":0,"G":0,"L":0}""");
        Need(!PickupFrame.Shape(malformed.RootElement)&&f.Valid(true,target)&&!f.Valid(false,target) &&
            !(f with{P=9}).Valid(true,target)&&!(f with{G=3}).Valid(true,target),"wire shape");
        Pass($"strict payload, actor/receipt validation and maximum sequence/receipt widths ({length} bytes)");
    }
    public static void Main(string[] args)
    {
        if(Environment.UserName!="WDAGUtilityAccount" || System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Any(n=>n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up &&
                n.NetworkInterfaceType!=System.Net.NetworkInformation.NetworkInterfaceType.Loopback &&
                n.GetIPProperties().UnicastAddresses.Count>0))throw new InvalidOperationException("Offline Windows Sandbox required.");
        if(args.Length!=2)throw new ArgumentException("Expected pinned 0.8.0 and 0.9.0 DLL paths.");
        Shape();Arrival(0);Arrival(1);Delivery();Restart(false);Restart(true);MapAndRange();Deferred();Sockets();
        MismatchedCampaign();MultiObject();CatalogIdentity();
        foreach(bool oldHost in new[]{true,false}){Legacy(args[0],oldHost,false);Legacy(args[1],oldHost,true);}
        Console.WriteLine($"{passed} collectible transport scenarios passed");
    }
}
