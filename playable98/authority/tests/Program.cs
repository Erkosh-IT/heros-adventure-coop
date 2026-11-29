using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HerosAdventureCoop.Stash;

internal static class Program
{
    internal static void Check(bool ok,string what){if(!ok)throw new Exception(what);}
    static int Main(string[] args)
    {
        var root=Path.GetFullPath(args.Length==0 ? Path.Combine(Path.GetTempPath(),"hero-repeat-"+Guid.NewGuid().ToString("N")) : args[0]);
        Directory.CreateDirectory(root);
        using(var pair=new Pair(Path.Combine(root,"sequential"),2,0)){
            pair.Open();
            foreach(var op in new[]{(true,true),(false,false),(false,true),(true,false)}){
                var side=op.Item1?pair.Host:pair.Join;
                Check(side.Request(op.Item2,1),"request refused: "+side.PendingText);
                pair.Until(()=>side.PendingText?.Contains("restart")==true);
                int before=side.Available;
                Check(!side.Request(op.Item2,1),"second request while pending");
                pair.Restart();
                pair.Until(()=>!pair.Host.Pending && !pair.Join.Pending && pair.Host.Revision==pair.Join.Revision);
                Check(pair.HostBag.Count+pair.JoinBag.Count+pair.Host.Available==2,"conservation failed");
                Console.WriteLine($"PASS transfer Host={pair.HostBag.Count} Join={pair.JoinBag.Count} stash={pair.Host.Available} revision={pair.Host.Revision}");
            }
            Check(pair.Host.Revision==9 && pair.HostBag.Count==2 && pair.JoinBag.Count==0 && pair.Host.Available==0,"terminal state");
            Check(pair.IntentIds.Count==4 && pair.FinalIds.SetEquals(pair.IntentIds),"missing immutable receipts");
            Check(!pair.Join.Request(true,1)&&!pair.Host.Request(false,1),"insufficient quantity");
            pair.HostBag.RollBack();Check(pair.Host.Request(true,1),"validly formed stale request");
            pair.Until(()=>pair.Host.PendingText?.Contains("last verified")==true);
            Check(pair.Host.Revision==9 && pair.HostBag.Applies==2,"stale certificate reused");
            Console.WriteLine("PASS four unique receipts, rejected replayed actor checkpoint and invalid amount");
        }
        using(var pair=new Pair(Path.Combine(root,"race"),2,0)){
            pair.Open();
            Check(pair.Host.Request(true,2),"quantity two");
            pair.Until(()=>pair.Host.PendingText?.Contains("restart")==true);
            pair.Restart();pair.Until(()=>pair.Host.Available==2 && pair.Join.Available==2);
            Check(pair.Host.Request(false,2) && pair.Join.Request(false,2),"concurrent request precondition");
            pair.Until(()=>pair.HostBag.Applies+pair.JoinBag.Applies==2 && (pair.Host.PendingText?.Contains("restart")==true||pair.Join.PendingText?.Contains("restart")==true));
            pair.Restart();pair.Until(()=>pair.Host.Revision==5 && pair.Join.Revision==5 && !pair.Host.Pending && !pair.Join.Pending);
            Check(pair.HostBag.Count+pair.JoinBag.Count==2 && pair.Host.Available==0,"simultaneous grants");
            Console.WriteLine("PASS two-pill transfer and competing withdrawals debit once");
        }
        using(var pair=new Pair(Path.Combine(root,"cut"),1,0)){
            pair.Open(); Check(pair.Host.Request(true,1),"fund replay");
            pair.Until(()=>pair.Host.PendingText?.Contains("restart")==true);
            pair.Restart();pair.Until(()=>pair.Join.Available==1);
            pair.JoinBag.InterruptBeforeSaving=true;
            Check(pair.Join.Request(false,1),"request interruption");
            pair.Until(()=>pair.JoinBag.Count==1);
            pair.Restart();pair.Until(()=>pair.JoinBag.Applies==2 && pair.JoinBag.Count==1 && pair.Join.PendingText?.Contains("restart")==true);
            pair.Restart();pair.Until(()=>pair.Host.Revision==5 && pair.Join.Revision==5 && !pair.Join.Pending);
            Check(pair.Host.Available==0 && pair.JoinBag.Count==1 && pair.IntentIds.Count==2 && pair.FinalIds.Count==2,"incorrect replay completion");
            Console.WriteLine("PASS interrupted unsaved withdrawal uses one bounded replay and original receipt");
        }
        using(var pair=new Pair(Path.Combine(root,"tampered"),2,0)){
            pair.Open();pair.Close();
            var path=Directory.GetFiles(Path.Combine(pair.Home,"Host","coop-stash-v098"),"*.bin").Single();
            var bytes=File.ReadAllBytes(path);bytes[^1]^=1;File.WriteAllBytes(path,bytes);
            bool refused=false;try{pair.Open();}catch(IOException){refused=true;}
            Check(refused,"tampered book accepted");
            File.Delete(path);
            refused=false;try{pair.Open();}catch(IOException){refused=true;}
            Check(refused,"missing ledger reinitialized");
            Console.WriteLine("PASS altered or deleted ledger remains unavailable");
        }
        using(var pair=new Pair(Path.Combine(root,"partial"),1,0)){
            pair.Open();Check(pair.Host.Request(true,1),"fund partial");
            pair.Until(()=>pair.Host.PendingText?.Contains("restart")==true);
            pair.Restart();pair.Until(()=>pair.Join.Available==1);
            pair.JoinBag.InterruptBeforeSaving=true;
            Check(pair.Join.Request(false,1),"request partial");
            pair.Until(()=>pair.JoinBag.Count==1);
            pair.JoinBag.TornSave();
            pair.Restart();
            pair.PumpFor(1800);
            Check(pair.JoinBag.Count==1 && pair.JoinBag.Applies==1 && pair.Host.Reserved==1 && pair.Join.Pending &&
                !pair.Join.Request(false,1),"torn save replayed an ambiguous grant");
            Console.WriteLine("PASS conflicting persisted slot/recipient bag remains held");
        }
        string legacy=Path.Combine(root,"legacy");
        string token="00112233445566778899AABBCCDDEEFF"; Guid campaign=Guid.NewGuid();
        var oldPath=Path.Combine(legacy,"coop-stash-deposit-v1");
        Directory.CreateDirectory(oldPath);File.WriteAllText(Path.Combine(oldPath,campaign.ToString("N")+".owner"),"");
        bool held=false;try{using var _=new TransferBook(legacy,campaign,token,true,true);}catch(IOException){held=true;}
        Check(held && !Directory.Exists(Path.Combine(legacy,"coop-stash-v098")),"legacy ownership replaced");
        Console.WriteLine("PASS legacy campaign preserved, including an orphan ownership record");
        int endpoint;
        using(var s=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))){endpoint=((IPEndPoint)s.Client.LocalEndPoint).Port;}
        using(var current=new RepeatStash(true,"127.0.0.1",endpoint,campaign,token,Path.Combine(root,"mixed"),true,new Bag(2)))
        using(var old=new WithdrawalWire(false,"127.0.0.1",endpoint,token,campaign)){
            var deadline=Environment.TickCount64+1300;
            while(Environment.TickCount64<deadline){old.Tick(campaign);current.Tick();Thread.Sleep(8);}
            Check(!current.Ready && !old.Ready && !current.Request(true,1),"version mismatch negotiated writes");
        }
        Console.WriteLine("PASS live 0.9.6/7 withdrawal peer cannot negotiate 0.9.8 writes");
        using(var pair=new Pair(Path.Combine(root,"reconnect"),1,0)){
            pair.Open();
            Check(pair.Host.Request(true,1),"request before authority restart");
            pair.Until(()=>pair.Host.PendingText?.Contains("restart")==true);
            pair.RestartHostWhileJoinLives();
            pair.Until(()=>pair.Join.Ready && pair.Join.Available==1 && pair.Host.Revision==3);
            Check(pair.HostBag.Count==0 && pair.HostBag.Applies==1 && pair.JoinBag.Applies==0,"authority reconnect changed inventory");
        }
        Console.WriteLine("PASS live Join expires the disconnected Host and reconnects to its durable reservation");
        return 0;
    }
}

internal sealed class Bag:ITransferBag
{
    public Guid ProcessId {get;private set;}=Guid.NewGuid();
    public int? Count => count;
    internal int Applies;
    internal bool InterruptBeforeSaving;
    private int count,persisted;
    private readonly string original;
    private readonly int initial;
    private string slot;
    private Guid savedId;
    private BagSave save;
    static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal Bag(int n){count=persisted=initial=n;slot=original=Hash(Guid.NewGuid().ToString());}
    public BagIntent Prepare(bool deposit,int q){
        if(deposit && count<q)throw new InvalidOperationException("insufficient");
        return new BagIntent(ProcessId,slot,Hash("bag"+count),Hash("bag"+(count+(deposit?-q:q))),count);
    }
    public void Apply(Guid id,bool deposit,int q,BagIntent expect,Action recordApplied){
        Program.Check(Prepare(deposit,q)==expect,"stale preimage");
        count+=deposit?-q:q;Applies++;
        recordApplied();
        if(InterruptBeforeSaving){InterruptBeforeSaving=false;return;}
        persisted=count;slot=Hash(Guid.NewGuid().ToString());savedId=id;save=new BagSave(slot,Hash("bag"+count));
    }
    public BagSave Saved(Guid id)=>savedId==id?save:null;
    public bool VerifyFresh(BagIntent intent,BagSave s)=>ProcessId!=intent.Writer && s.Slot==slot && Hash("bag"+persisted)==s.Bag;
    internal void Restart(){ProcessId=Guid.NewGuid();count=persisted;savedId=Guid.Empty;}
    internal void RollBack(){slot=original;count=persisted=initial;}
    internal void TornSave(){persisted=count;slot=Hash("incomplete");}
}

internal sealed class Pair:IDisposable
{
    internal readonly string Home;
    private readonly int port;
    private readonly Guid campaign=Guid.NewGuid();
    internal readonly Bag HostBag,JoinBag;
    internal RepeatStash Host,Join;
    internal readonly HashSet<string> IntentIds=new(),FinalIds=new();
    internal Pair(string path,int host,int join){Home=path;HostBag=new Bag(host);JoinBag=new Bag(join);
        using var socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));port=((IPEndPoint)socket.Client.LocalEndPoint).Port;}
    internal void Open(){
        string token="00112233445566778899AABBCCDDEEFF";
        Host=new RepeatStash(true,"127.0.0.1",port,campaign,token,Path.Combine(Home,"Host"),true,HostBag);
        Join=new RepeatStash(false,"127.0.0.1",port,campaign,token,Path.Combine(Home,"Join"),false,JoinBag);
        Host.Trace=Join.Trace=s=>{
            string[] f=s.Split(' ');
            if(f[1]=="INTENT")IntentIds.Add(f[2]);if(f[1]=="FINAL")FinalIds.Add(f[2]);
            if(f[1]=="HOLD")Console.WriteLine(s);
        };
        Until(()=>Host.Ready && Join.Ready);
    }
    internal void RestartHostWhileJoinLives(){
        Host.Dispose();
        long limit=Environment.TickCount64+7000;
        while(Join.Ready && Environment.TickCount64<limit){Join.Tick();Thread.Sleep(8);}
        Program.Check(!Join.Ready && !Join.CanRequest(false,1,out _),"disconnected Join retained spend capability");
        HostBag.Restart();
        Host=new RepeatStash(true,"127.0.0.1",port,campaign,"00112233445566778899AABBCCDDEEFF",Path.Combine(Home,"Host"),true,HostBag);
    }
    internal void Until(Func<bool> condition){
        long limit=Environment.TickCount64+14000;
        do{Host.Tick();Join.Tick();if(condition())return;Thread.Sleep(8);}while(Environment.TickCount64<limit);
        throw new Exception($"Timeout ({Host.Status}, {Host.PendingText}, {Host.Revision}; {Join.Status}, {Join.PendingText}, {Join.Revision})");
    }
    internal void Restart(){Close();HostBag.Restart();JoinBag.Restart();Open();}
    internal void PumpFor(int ms){long end=Environment.TickCount64+ms;do{Host.Tick();Join.Tick();Thread.Sleep(8);}while(Environment.TickCount64<end);}
    internal void Close(){Host?.Dispose();Join?.Dispose();Host=Join=null;}
    public void Dispose()=>Close();
}
