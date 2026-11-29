using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using HerosAdventureCoop;
using HerosAdventureCoop.Stash;

try
{
const string token="000102030405060708090A0B0C0D0E0F";
Guid campaign=Guid.Parse("97ef0097-2ead-49a8-a3c1-5a0c693fb042");
string root=args[0];
Directory.CreateDirectory(root);
void Check(bool ok,string what){if(!ok)throw new Exception(what);}
if(args.Length==1)
{
    // Independent process lifetimes and real authenticated loopback messages; native save calls are a test double.
    void Child(string stage,int expected,string directory=null)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};
        if(Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add(directory ?? root); start.ArgumentList.Add(stage);
        using var child=Process.Start(start)!;
        if(!child.WaitForExit(18000)){child.Kill(true);throw new Exception(stage+" timed out");}
        Check(child.ExitCode==expected,stage+" exit "+child.ExitCode);
    }
    Child("prepare",66);
    Child("mismatch",0);
    Child("replay",0);
    Child("verify",0);
    Child("complete",0);
    string interrupted=Path.Combine(root,"second-interruption");
    Child("prepare",66,interrupted);
    Child("replay-interrupt",66,interrupted);
    Child("hold",0,interrupted);
    string armed=Path.Combine(root,"ambiguous");
    Child("prepare-armed",65,armed);
    Child("hold",0,armed);
    CheckLedger(root,campaign,token);
    return;
}
string stage=args[1];
Paths.BepInExRootPath=root;
using var probe=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
int port=((IPEndPoint)probe.Client.LocalEndPoint!).Port;
probe.Close();
using var host=new WithdrawalWire(true,"127.0.0.1",port,token,campaign);
WithdrawalRuntime.Start(new ManualLogSource(),false,"127.0.0.1",port,campaign,token,null);
Guid session=Guid.NewGuid();
string journal=Path.Combine(root,"coop-withdrawal-v1",campaign.ToString("N"),"recipient.bin");
string receipt=Path.Combine(root,"request.json"), writer=Path.Combine(root,"writer.txt");
void Pump(int ms,Func<bool> done=null)
{
    var end=Environment.TickCount64+ms;
    do{host.Tick(session);WithdrawalRuntime.Tick(session);if(done?.Invoke()==true)return;Thread.Sleep(8);}while(Environment.TickCount64<end);
    Check(done==null,"timed out: "+stage);
}
WithdrawalMessage WaitFor(WithdrawalVerb verb)
{
    WithdrawalMessage result=null;
    Pump(4200,()=>host.TryRead(out result)&&result.Verb==verb);
    return result;
}
if(stage=="mismatch")NativeDeposit.Stage="Mismatch";
Pump(5000,()=>host.Ready && (stage=="mismatch" || WithdrawalRuntime.Ready));
if(stage=="prepare" || stage=="prepare-armed"){
    WithdrawalRuntime.Request();
    var req=WaitFor(WithdrawalVerb.Request);
    File.WriteAllText(receipt,JsonSerializer.Serialize(req));
    NativeDeposit.Stage=stage=="prepare" ? "Added" : "Armed";
    host.Set(WithdrawalVerb.Permit,req.Receipt,req.Payload);Pump(3500);
    throw new Exception("Missing simulated interruption");
}
var original=JsonSerializer.Deserialize<WithdrawalMessage>(File.ReadAllText(receipt))!;
string prefix=original.Payload+"|replay|";
if(stage=="mismatch" || stage=="complete" || stage=="hold"){
    var prior=File.ReadAllBytes(journal);
    host.Set(WithdrawalVerb.Permit,original.Receipt,prefix+NativeDeposit.ProcessId.ToString("N"));Pump(750);
    Check(!host.TryRead(out _)&&NativeDeposit.AddCalls==0&&prior.SequenceEqual(File.ReadAllBytes(journal)),stage+" accepted permit");
    Console.WriteLine("PASS "+stage+" refused further grants and preserved journal");
}else if(stage=="replay" || stage=="replay-interrupt"){
    var req=WaitFor(WithdrawalVerb.Request);
    Check(req.Receipt==original.Receipt && req.Payload==prefix+NativeDeposit.ProcessId.ToString("N"),"Incorrect replay identity");
    host.Set(WithdrawalVerb.Permit,req.Receipt,original.Payload);Pump(450);
    host.Set(WithdrawalVerb.Permit,Guid.NewGuid(),req.Payload);Pump(450);
    host.Set(WithdrawalVerb.Permit,req.Receipt,prefix+Guid.NewGuid().ToString("N"));Pump(450);
    Check(NativeDeposit.AddCalls==0,"Foreign, stale or ordinary permit granted");
    if(stage=="replay-interrupt")NativeDeposit.Stage="Added";
    host.Set(WithdrawalVerb.Permit,req.Receipt,req.Payload);
    var proof=WaitFor(WithdrawalVerb.Proof);
    Check(proof.Payload==original.Payload+"|"+NativeDeposit.D+"|-|"+NativeDeposit.ProcessId.ToString("N"),"Writer certified own checkpoint");
    Pump(600);
    Check(NativeDeposit.AddCalls==1,"Expected exactly one replay invocation");
    File.WriteAllText(writer,NativeDeposit.ProcessId.ToString("N"));
    Console.WriteLine("PASS original receipt and checkpoint replayed once; expired permits rejected");
}else{
    NativeDeposit.Fresh=true;
    string id=File.ReadAllText(writer);
    string saved=original.Payload+"|"+NativeDeposit.D;
    WithdrawalMessage msg=null;
    Pump(4500,()=>host.TryRead(out msg)&&msg.Verb==WithdrawalVerb.Proof && msg.Payload==saved+"|"+NativeDeposit.ProcessId.ToString("N")+"|"+id);
    host.Set(WithdrawalVerb.Final,original.Receipt,saved);
    Pump(500);
    string Body()=>Encoding.ASCII.GetString(File.ReadAllBytes(journal).AsSpan(32));
    Check(Body().Contains("|Saved|"),"Legacy acknowledgment finalized replay");
    host.Set(WithdrawalVerb.Final,original.Receipt,saved+"|"+id);Pump(850);
    Check(Body().Contains("|Complete|")&&NativeDeposit.AddCalls==0,"Fresh checkpoint did not finalize");
    Console.WriteLine("PASS fresh-process postimage and bound acknowledgment finalized original receipt");
}
WithdrawalRuntime.Stop();

static void CheckLedger(string root,Guid campaign,string token)
{
    var item=Guid.NewGuid();var host=Guid.NewGuid();var grant=Guid.NewGuid();
    var recipient=Guid.NewGuid();var origin=Guid.NewGuid();var writer=Guid.NewGuid();
    string a=NativeDeposit.A,b=NativeDeposit.B,c=NativeDeposit.C,d=NativeDeposit.D;
    string folder=Path.Combine(root,"host");
    void Must(bool result){if(!result)throw new Exception("Ledger operation refused");Thread.Sleep(750);}
    using(var ledger=StashLedger.OpenOrCreate(folder,campaign,folder,token,true)){
        Must(ledger.Begin(item,host,a,b,c));Must(ledger.Removed(item,host,c));Must(ledger.Saved(item,host,c,d));
        Must(ledger.Commit(item,Guid.NewGuid(),c,d));Must(ledger.Reserve(grant,recipient,origin,a,b,c));
        if(ledger.AuthorizeReplay(grant,recipient,origin,d,b,c,writer) || ledger.AuthorizeReplay(grant,recipient,origin,a,b,c,origin))
            throw new Exception("Accepted wrong checkpoint or original grant process");
        Must(ledger.AuthorizeReplay(grant,recipient,origin,a,b,c,writer));
    }
    using var reload=StashLedger.OpenOrCreate(folder,campaign,folder,token,false);
    var revision=reload.Snapshot.Revision;
    if(!reload.AuthorizeReplay(grant,recipient,origin,a,b,c,writer) || reload.Snapshot.Revision!=revision ||
        reload.AuthorizeReplay(grant,recipient,origin,a,b,c,Guid.NewGuid()) || reload.Available!=0 || reload.Reserved!=1)
        throw new Exception("Replay reservation was reassigned after Host restart");
    Must(reload.SealWithdrawalSave(grant,recipient,writer,c,d));
    foreach(var invalid in new[]{origin,writer}){
        bool refused=false;
        try{reload.FinalizeWithdrawal(grant,recipient,invalid,c,d);}catch(InvalidOperationException){refused=true;}
        if(!refused)throw new Exception("Grant writer certified its own save");
    }
    Must(reload.FinalizeWithdrawal(grant,recipient,Guid.NewGuid(),c,d));
    if(reload.Available!=0||reload.Reserved!=0||reload.Finalized!=1)throw new Exception("Unexpected final balances");
    Console.WriteLine("PASS Host restart retained original replay binding, refused second writer and required fresh proof for exactly one finalization");
}



}
catch(Exception error)
{
    Console.WriteLine("FAIL "+error);
    Environment.ExitCode=1;
}
