using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Logging;
using HerosAdventureCoop;
using HerosAdventureCoop.Stash;

internal static class TerminalReplay
{
    internal static void Check(string folder,string token)
    {
        var c=Guid.NewGuid();
        var k=HMACSHA256.HashData(Convert.FromHexString(token),Encoding.ASCII.GetBytes("withdraw/recipient/1/"+c.ToString("N")));
        var who=new Guid(HMACSHA256.HashData(k,Encoding.ASCII.GetBytes("single paired Join")).AsSpan(0,16));
        var deposit=Guid.NewGuid();var original=Guid.NewGuid();var withdrawn=Guid.NewGuid();var recipientOrigin=Guid.NewGuid();
        string slot=NativeDeposit.A, before=NativeDeposit.B, after=NativeDeposit.C, saved=NativeDeposit.D;
        using var ledger=StashLedger.OpenOrCreate(folder,c,folder,token,true);
        // Fixture setup models separate native actions and allows OS file observers
        // to release each freshly replaced image before the next simulated action.
        Thread.Sleep(750);
        ledger.Begin(deposit,original,slot,before,after);
        Thread.Sleep(750);
        ledger.Removed(deposit,original,after);
        Thread.Sleep(750);
        ledger.Saved(deposit,original,after,saved);
        Thread.Sleep(750);
        ledger.Commit(deposit,Guid.NewGuid(),after,saved);
        string file=Path.Combine(folder,c.ToString("N"),"ledger.bin");
        string LedgerHash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        using var probe=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        int port=((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        probe.Close();
        WithdrawalRuntime.Start(new ManualLogSource(),true,"127.0.0.1",port,c,token,ledger);
        using var peer=new WithdrawalWire(false,"127.0.0.1",port,token,c);
        Guid session=Guid.NewGuid();
        void Pump(int ms)
        {
            var until=Environment.TickCount64+ms;
            do{peer.Tick(session);WithdrawalRuntime.Tick(session);Thread.Sleep(8);}while(Environment.TickCount64<until);
        }
        string common=$"23204|1|{who:N}|{recipientOrigin:N}|{slot}|{before}|{after}";
        string funded=LedgerHash();
        Pump(2500);
        if(!peer.Ready)throw new Exception("Not connected");
        NativeDeposit.VerifiedTerminalReadOnly=true;
        peer.Set(WithdrawalVerb.Request,withdrawn,common);Pump(850);
        if(ledger.Withdrawal!=null || LedgerHash()!=funded)throw new Exception("Opened withdrawal with read-only evidence");
        peer.Clear();
        ledger.Reserve(withdrawn,who,recipientOrigin,slot,before,after);
        string reserved=LedgerHash();
        string proof=common+"|"+saved+"|"+Guid.NewGuid().ToString("N");
        peer.Set(WithdrawalVerb.Proof,withdrawn,proof);Pump(850);
        if(ledger.Reserved!=1 || LedgerHash()!=reserved || peer.TryRead(out _))throw new Exception("Advanced unresolved withdrawal using weaker read-only evidence");
        peer.Clear();
        ledger.SealWithdrawalSave(withdrawn,who,recipientOrigin,after,saved);
        Thread.Sleep(750);
        ledger.FinalizeWithdrawal(withdrawn,who,Guid.NewGuid(),after,saved);
        string final=LedgerHash();
        peer.Set(WithdrawalVerb.Proof,Guid.NewGuid(),proof);Pump(850);
        if(peer.TryRead(out _))throw new Exception("Acknowledged foreign receipt");
        // The Host has seen only a successor generation; terminal state is ineligible
        // for a new grant even if the authenticated peer knows the original receipt.
        peer.Set(WithdrawalVerb.Request,withdrawn,common);Pump(850);
        if(peer.TryRead(out _) || LedgerHash()!=final)throw new Exception("Terminal request produced authority");
        string[] fields=proof.Split('|');
        var changes=new (int index,string value)[]{
            (0,"27103"),(1,"2"),(2,Guid.NewGuid().ToString("N")),(3,Guid.NewGuid().ToString("N")),
            (4,saved),(5,slot),(6,slot),(7,slot),(8,recipientOrigin.ToString("N")),(8,"-")};
        foreach(var change in changes)
        {
            var bad=(string[])fields.Clone();
            bad[change.index]=change.value;
            peer.Set(WithdrawalVerb.Proof,withdrawn,string.Join('|',bad));Pump(850);
            if(peer.TryRead(out _) || LedgerHash()!=final)
                throw new Exception("Accepted invalid terminal proof field "+change.index);
        }
        Console.WriteLine("PASS terminal request plus ten independently altered proof fields yielded no messages and retained final ledger bytes");
        peer.Set(WithdrawalVerb.Proof,withdrawn,proof);Pump(1200);
        if(!peer.TryRead(out var result) || result.Verb!=WithdrawalVerb.Final || result.Receipt!=withdrawn || result.Payload!=common+"|"+saved ||
            ledger.Available!=0 || ledger.Reserved!=0 || ledger.Finalized!=1 || LedgerHash()!=final)
            throw new Exception("Authenticated final replay did not preserve ledger bytes");
        // Simulate loss of the above acknowledgment. Polling delivers the same
        // immutable response; the peer must not receive a second permit.
        Pump(850);
        if(!peer.TryRead(out var repeated) || repeated!=result || LedgerHash()!=final ||
            ledger.Available!=0 || ledger.Reserved!=0 || ledger.Finalized!=1)
            throw new Exception("Final acknowledgment retry changed receipt, balance, or wire response");
        WithdrawalRuntime.Stop();
        Console.WriteLine("PASS successor-slot read-only guard refused new/pending writes and foreign proof; matching final acknowledgment replay left ledger bytes identical");
    }
}
