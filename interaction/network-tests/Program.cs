using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using HerosAdventureCoop.Net;
using HerosAdventureCoop.NetworkTests;

static class DoorTests
{
    static readonly DoorTarget target = new(1100,116,117,23,25,0,2);
    const string address = "127.0.0.1";
    static readonly string token = Guid.NewGuid().ToString("N");
    static int passed;
    static void Require(bool condition, string why)
    {
        if (!condition) throw new InvalidOperationException(why);
    }
    static void Pass(string what) { Console.WriteLine("PASS "+what); passed++; }
    static int FreePort()
    {
        using var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }

    // Deterministic heartbeat delivery lets a test drop exactly the request,
    // result or applied acknowledgement without disturbing v2 position liveness.
    sealed class Pair
    {
        internal readonly Stopwatch Clock=Stopwatch.StartNew();
        internal readonly DoorChannel Host, Join;
        internal GridPosition HostPos=new(target.Map,24,25,0), JoinPos=new(target.Map,22,25,0);
        internal bool HostOpen,JoinOpen,BlockReplica;
        internal int HostMutations,JoinMutations;
        internal long He=1,Je=1;
        internal string Session="first";
        internal Pair()
        {
            Host=new DoorChannel(true,target,Clock); Join=new DoorChannel(false,target,Clock);
            for(int i=0;i<3;i++) Beat();
        }
        internal void Publish()
        {
            Host.Position(HostPos,He,Clock.ElapsedMilliseconds);
            Join.Position(JoinPos,Je,Clock.ElapsedMilliseconds);
        }
        internal void ToHost(DoorFrame? f) => Host.Receive(Session,He,Je,He,JoinPos,f,Clock.ElapsedMilliseconds);
        internal void ToJoin(DoorFrame? f) => Join.Receive(Session,He,Je,Je,HostPos,f,Clock.ElapsedMilliseconds);
        internal void HostTick() => Host.Pump(HostOpen,op=>{
            Require(!op.Replica && op.Desired!=HostOpen,"duplicate host effect");
            HostOpen=op.Desired; HostMutations++; return true;
        });
        internal void JoinTick() => Join.Pump(JoinOpen,op=>{
            Require(op.Replica && op.Desired!=JoinOpen,"duplicate replica effect");
            if (BlockReplica) return false;
            JoinOpen=op.Desired; JoinMutations++; return true;
        });
        internal void Beat()
        {
            Publish(); ToHost(Join.ToSend(Session,He,Je)); HostTick();
            ToJoin(Host.ToSend(Session,He,Je)); JoinTick();
        }
    }

    static void ControlledDelivery()
    {
        var p=new Pair();
        Require(p.Host.Negotiated && p.Join.Negotiated && p.Join.TryRequest(true),"missing negotiated request");
        var request=p.Join.ToSend(p.Session,p.He,p.Je)!.Value;
        p.ToHost(null); p.HostTick();
        Require(!p.HostOpen && p.Join.Pending,"dropped request applied");
        var retry=p.Join.ToSend(p.Session,p.He,p.Je);
        Require(request==retry,"retry changed request identity");
        p.ToHost(retry); p.HostTick();
        var result=p.Host.ToSend(p.Session,p.He,p.Je)!.Value;
        Require(p.HostOpen && !p.JoinOpen && p.HostMutations==1 && p.Join.Pending,"lost result assumed delivered");
        p.ToHost(request); p.HostTick();
        Require(p.HostMutations==1 && result==p.Host.ToSend(p.Session,p.He,p.Je),"duplicate caused an effect");
        p.BlockReplica=true; p.ToJoin(result); p.JoinTick();
        Require(!p.JoinOpen && !p.Join.Pending && !p.Host.TryRequest(false),"authority advanced before replica confirmation");
        p.BlockReplica=false; Thread.Sleep(330); p.ToJoin(result); p.JoinTick();
        Require(p.JoinOpen && p.JoinMutations==1,"blocked replica failed to recover");
        p.ToJoin(result); p.JoinTick();
        Require(!p.Host.TryRequest(false),"host advanced with dropped applied ack");
        p.Beat();
        Require(p.Host.TryRequest(false),"no host request after convergence");
        p.Beat(); p.Beat();
        Require(!p.HostOpen && !p.JoinOpen && p.HostMutations==2 && p.JoinMutations==2,"host action did not converge");
        Pass("lost request/result/applied ACK, repeated request/snapshot, blocked replica recovery, both actors");

        p.ToHost(request); p.HostTick();
        Require(!p.HostOpen && p.HostMutations==2,"replayed completed ID modified native state");
        long rev=p.Host.Revision;
        p.ToHost(request with{I=2,R=1,G=rev});p.HostTick();
        Require(p.Host.ToSend(p.Session,p.He,p.Je) is {I:2,A:2},"stale revision was not rejected");
        p.JoinPos=p.JoinPos with{X=99};
        p.ToHost(request with{I=3,R=rev,G=rev});p.HostTick();
        Require(p.Host.ToSend(p.Session,p.He,p.Je) is {I:3,A:2} && !p.HostOpen,"out-of-reach request applied");
        p.ToHost(request with{I=4,R=rev,G=rev,T=target.Door+1});p.HostTick();
        Require(p.Host.ToSend(p.Session,p.He,p.Je) is {I:3,A:2},"incorrect target accepted");
        Pass("retired request, stale revision, wrong target and out-of-reach actor");

        var epoch=new Pair();
        Require(epoch.Join.TryRequest(true),"epoch test setup failed");
        var before=epoch.Join.ToSend(epoch.Session,epoch.He,epoch.Je);
        epoch.ToHost(before);
        epoch.HostPos=epoch.HostPos with{Map=1000}; epoch.He++; epoch.Publish(); epoch.HostTick();
        Require(!epoch.Host.Negotiated&&!epoch.HostOpen&&epoch.Host.ToSend(epoch.Session,1,1)==null,"map change retained pending write");
        epoch.HostPos=epoch.HostPos with{Map=target.Map};epoch.He++;epoch.Beat();epoch.Beat();
        Require(!epoch.Join.Pending && !epoch.HostOpen && epoch.Host.Revision==1,"re-entry duplicated intent");
        Require(epoch.Join.TryRequest(true),"re-entry not ready"); epoch.Beat();epoch.Beat();
        epoch.Host.Lost();epoch.Join.Lost();
        Require(!epoch.Host.Negotiated && !epoch.Join.Negotiated && epoch.Host.KnownOpen==null,"disconnected state exposed");
        epoch.Session="new";epoch.JoinOpen=false;epoch.Beat();epoch.Beat();
        Require(epoch.JoinOpen && epoch.Host.Revision==2 && epoch.HostMutations==1,"reconnect lost host authority");
        Pass("map epoch cancellation, same-map return, disconnect and state recovery");
        var concurrent=new Pair();
        Require(concurrent.Host.TryRequest(true)&&concurrent.Join.TryRequest(true),"simultaneous requests not queued");
        concurrent.Beat();concurrent.Beat();
        Require(concurrent.HostOpen&&concurrent.JoinOpen&&concurrent.Host.Revision==2&&concurrent.HostMutations==1,"same expected revision was applied twice");
        Require(concurrent.Join.TryRequest(true),"duplicate desired state request refused at API");
        concurrent.Beat();concurrent.Beat();
        Require(concurrent.JoinMutations==1&&concurrent.HostMutations==1&&concurrent.Host.Revision==2,"same desired state duplicated a change");
        Pass("concurrent requests and same desired state do not duplicate the native effect");
    }

    static void Sockets()
    {
        int port=FreePort();
        using var relay=new LoopbackRelay(port);
        using var h=new DiamondLink(true,address,port,token,target);
        var j=new DiamondLink(false,address,relay.Port,token,target);
        bool hs=false,js=false;int hc=0,jc=0;
        void Tick()
        {
            h.Publish(target.Map,24,25,0);j.Publish(target.Map,22,25,0);
            h.Door!.Pump(hs,op=>{hs=op.Desired;hc++;return true;});
            j.Door!.Pump(js,op=>{js=op.Desired;jc++;return true;});
            Require(h.Fault==null&&j.Fault==null,"socket fault "+h.Fault+" "+j.Fault);
        }
        try
        {
            relay.Until(()=>{Tick();return j.Door!.TryRequest(true);},"capability negotiation failed");
            byte[]? original=null;
            relay.Until(()=>{
                Tick();
                if(relay.LastToHost is byte[] data && JsonSerializer.Deserialize<Packet>(data).D is {I:1}) original=data;
                return hs && js && original!=null;
            },"wire action never delivered");
            Require(hc==1&&jc==1,"wire delivered duplicates");
            relay.ToHost(original!);
            relay.During(350,Tick);
            Require(hc==1&&jc==1,"old datagram duplicated state");
            j.Dispose();
            relay.Until(()=>{h.Publish(target.Map,24,25,0);return !h.Door!.Negotiated;},"disconnect not detected",6500);
            relay.ToHost(original!);
            relay.During(350,()=>{h.Publish(target.Map,24,25,0);Require(!h.Door!.Negotiated,"retired packet revived session");});
            j=new DiamondLink(false,address,relay.Port,token,target);js=false;
            relay.Until(()=>{Tick();return js && h.Door!.TryRequest(false);},"fresh guest lost current state");
            relay.Until(()=>{Tick();return !hs&&!js;},"host-initiated result failed");
            Require(hc==2&&jc==3&&h.TryGetRemote(target.Map,out _)&&j.TryGetRemote(target.Map,out _),"v2 observations or effect counters regressed");
            Pass("real UDP negotiation, bidirectional changes, stale datagram and reconnect on unchanged v2 movement");
        }
        finally{j.Dispose();}
    }
    static void Compatibility(bool enabledHost)
    {
        int port=FreePort();
        using var h=new DiamondLink(true,address,port,token,enabledHost?target:null);
        using var j=new DiamondLink(false,address,port,token,enabledHost?null:target);
        var timer=Stopwatch.StartNew(); bool ok=false;
        do{
            h.Publish(target.Map,22,26,0);j.Publish(target.Map,24,26,0);
            ok=h.TryGetRemote(target.Map,out var a)&&j.TryGetRemote(target.Map,out var b)&&a.X==24&&b.X==22;
            if(!ok)Thread.Sleep(10);
        }while(!ok&&timer.ElapsedMilliseconds<5000);
        var d=(enabledHost?h.Door:j.Door)!;
        Require(ok&&!d.Negotiated&&!d.TryRequest(true),"capability fallback failed");
        Pass("position-only v2 peer on "+(enabledHost?"Join":"Host")+" keeps movement and cannot negotiate writes");
    }
    static void ArchivedCompatibility(string path, bool legacyHost)
    {
        const string pin="6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20";
        const BindingFlags members=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        var bytes=File.ReadAllBytes(path);
        Require(Convert.ToHexString(SHA256.HashData(bytes))==pin,"0.8 plugin pin mismatch");
        var legacy=Assembly.Load(bytes).GetType("HerosAdventureCoop.Net.DiamondLink",true)!;
        int port=FreePort();
        using var oldLink=(IDisposable)Activator.CreateInstance(legacy,members,null,
            [legacyHost,address,port,token],null)!;
        using var extended=new DiamondLink(!legacyHost,address,port,token,target);
        var publish=legacy.GetMethod("Publish",members)!;
        var remote=legacy.GetMethod("TryGetRemote",members)!;
        var clock=Stopwatch.StartNew();
        bool ok=false;
        do
        {
            extended.Publish(target.Map,24,25,0);
            publish.Invoke(oldLink,[target.Map,22,25,0]);
            object?[] args=[target.Map,null];
            if ((bool)remote.Invoke(oldLink,args)! && extended.TryGetRemote(target.Map,out var grid))
            {
                var legacyGrid=args[1]!;
                int x=(int)legacyGrid.GetType().GetProperty("X",members)!.GetValue(legacyGrid)!;
                int y=(int)legacyGrid.GetType().GetProperty("Y",members)!.GetValue(legacyGrid)!;
                ok=x==24&&y==25&&grid.X==22&&grid.Y==25;
            }
            if (!ok) Thread.Sleep(15);
        } while (!ok && clock.ElapsedMilliseconds<8000);
        Require(ok&&!extended.Door!.Negotiated&&!extended.Door.TryRequest(true),"pinned 0.8 interop failed");
        Pass("pinned 0.8 DLL as "+(legacyHost?"Host":"Join")+" exchanges both positions with opted-in 0.9");
    }

    static void WireShape()
    {
        var f=new DoorFrame(target.Map,target.Building,target.Door,long.MaxValue,long.MaxValue,false,2,long.MaxValue,1);
        var packet=new Packet(2,token,4,token,token,0,long.MaxValue,long.MaxValue,long.MaxValue,
            new GridPosition(int.MaxValue,short.MinValue,short.MinValue,short.MinValue),null,f);
        int size=UdpWire.Encode(packet).Length;
        Require(size<=512,"door frame exceeds wire limit");
        foreach(string json in new[]{"{}", """{"M":1,"B":1,"T":1,"R":0,"I":1,"O":true,"A":0,"G":1}""",
            """{"M":1,"B":1,"T":1,"R":0,"I":1,"O":0,"A":0,"G":1,"By":1}"""})
        {
            using var doc=JsonDocument.Parse(json);
            Require(!DoorFrame.Shape(doc.RootElement),"malformed door payload accepted");
        }
        Pass($"required door field types and v2 datagram limit ({size} bytes at maximum sequence widths for this target)");
    }

    static void Main(string[] args)
    {
        if(Environment.GetEnvironmentVariable("USERNAME")!="WDAGUtilityAccount" ||
            System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n=>
                n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up &&
                n.NetworkInterfaceType!=System.Net.NetworkInformation.NetworkInterfaceType.Loopback &&
                n.GetIPProperties().UnicastAddresses.Count>0))
            throw new InvalidOperationException("Run only inside offline Windows Sandbox.");
        if (args.Length!=1) throw new ArgumentException("Pass the path to the pinned 0.8 plugin.");
        WireShape();ControlledDelivery();Sockets();Compatibility(true);Compatibility(false);
        ArchivedCompatibility(args[0],true);ArchivedCompatibility(args[0],false);
        Console.WriteLine($"{passed} interaction scenarios passed");
    }
}
