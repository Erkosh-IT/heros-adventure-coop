using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using HerosAdventureCoop;
using HerosAdventureCoop.Stash;

const string token="000102030405060708090A0B0C0D0E0F";
if(args.Length==1)
{
    TerminalReplay.Check(Path.Combine(args[0],"terminal"),token);
    foreach(string stage in new[]{"Armed","Added","Saved"})
    {
        string root=Path.Combine(args[0],stage);
        Directory.CreateDirectory(root);
        int run(string mode)
        {
            var ps=new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute=false };
            if(Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                ps.ArgumentList.Add(typeof(Program).Assembly.Location);
            foreach(string a in new[]{root,stage,mode}) ps.ArgumentList.Add(a);
            using var p=Process.Start(ps)!;
            if(!p.WaitForExit(45000)){p.Kill(true); throw new Exception(mode+" timed out");}
            return p.ExitCode;
        }
        int expected=stage=="Armed"?65:stage=="Added"?66:0;
        if(run("prepare")!=expected || run("recover")!=0 || run("corrupt")!=0)throw new Exception(stage+" fixture failed");
        Console.WriteLine("PASS "+stage+" recipient journal across independent processes, duplicated permit and corrupted file");
    }
    return;
}

string folder=args[0], phase=args[1], mode=args[2];
Paths.BepInExRootPath=folder;
Guid campaign=Guid.Parse("96ef0096-2ead-49a8-a3c1-5a0c693fb042");
string transactionFile=Path.Combine(folder,"permit.json");
string journal=Path.Combine(folder,"coop-withdrawal-v1",campaign.ToString("N"),"recipient.bin");
using var probe=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
int port=((IPEndPoint)probe.Client.LocalEndPoint!).Port;
probe.Close();
void Start() => WithdrawalRuntime.Start(new ManualLogSource(),false,"127.0.0.1",port,campaign,token,null);
if(mode=="corrupt")
{
    var data=File.ReadAllBytes(journal); data[^1]^=1;File.WriteAllBytes(journal,data);
    try { Start(); throw new Exception("Unauthenticated journal accepted"); }
    catch(InvalidDataException) { WithdrawalRuntime.Stop(); }
    return;
}
using var host=new WithdrawalWire(true,"127.0.0.1",port,token,campaign);
Guid session=Guid.NewGuid();
Start();
void Pump(int ms,Func<bool> complete=null)
{
    var until=Environment.TickCount64+ms;
    do
    {
        host.Tick(session);WithdrawalRuntime.Tick(session);
        if(complete?.Invoke()==true)return;
        Thread.Sleep(10);
    }while(Environment.TickCount64<until);
    if(complete!=null)throw new Exception("Loopback evidence timeout");
}
Pump(10000,()=>WithdrawalRuntime.Ready && host.Ready);
if(mode=="prepare")
{
    WithdrawalRuntime.Request();
    WithdrawalMessage req=null;
    Pump(10000,()=>host.TryRead(out req) && req.Verb==WithdrawalVerb.Request);
    File.WriteAllText(transactionFile,JsonSerializer.Serialize(req));
    host.Set(WithdrawalVerb.Permit,Guid.NewGuid(),req.Payload);Pump(700);
    host.Set(WithdrawalVerb.Permit,req.Receipt,req.Payload+"x");Pump(700);
    if(NativeDeposit.AddCalls!=0)throw new Exception("Foreign permit granted");
    NativeDeposit.Stage=phase;
    host.Set(WithdrawalVerb.Permit,req.Receipt,req.Payload);
    WithdrawalMessage evidence=null;
    Pump(10000,()=>host.TryRead(out evidence) && evidence.Verb==WithdrawalVerb.Proof);
    if(NativeDeposit.AddCalls!=1 || !evidence.Payload.EndsWith("|-"))throw new Exception("Non-fresh save proof");
}
else
{
    var req=JsonSerializer.Deserialize<WithdrawalMessage>(File.ReadAllText(transactionFile))!;
    host.Set(WithdrawalVerb.Permit,req.Receipt,req.Payload);Pump(900);
    if(NativeDeposit.AddCalls!=0)throw new Exception("Redispatched after restart");
    if(phase=="Saved")
    {
        NativeDeposit.Fresh=true;
        WithdrawalMessage proof=null;
        Pump(10000,()=>host.TryRead(out proof) && proof.Verb==WithdrawalVerb.Proof &&
            proof.Payload.EndsWith("|"+NativeDeposit.ProcessId.ToString("N")));
        host.Set(WithdrawalVerb.Final,req.Receipt,req.Payload+"|"+NativeDeposit.D);
        Pump(900);
        if(!System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(journal),32,(int)new FileInfo(journal).Length-32).Contains("|Complete|"))
            throw new Exception("Missing receipt acknowledgment");
        host.Set(WithdrawalVerb.Permit,req.Receipt,req.Payload);
        Pump(900);
        if(NativeDeposit.AddCalls!=0)throw new Exception("Replayed after final");
    }
}
WithdrawalRuntime.Stop();
