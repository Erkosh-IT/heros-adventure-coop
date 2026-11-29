using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace HerosAdventureCoop.Stash;

// Tick and Request belong to the Unity thread. The wire never calls a game object.
internal sealed class RepeatStash : IDisposable
{
    private sealed record View(long Revision,int Available,string Actor,string Direction,int Quantity);
    private sealed record Command(Transfer Transfer,string Kind,Guid Writer,BagSave Save,Guid Fresh);
    private readonly bool host;
    private readonly Guid campaign;
    private readonly TransferBook book;
    private readonly WithdrawalWire wire;
    private readonly ITransferBag bag;
    private View peerView;
    private Command peerCommand;
    private string fault, notice;
    private long nextProof;
    private Guid checkedReceipt, freshProof, replayRequest;
    private bool announced;
    internal Action<string> Trace {get;set;}
    internal RepeatStash(bool host,string ipv4,int port,Guid campaign,string token,string bepInExRoot,bool bootstrap,ITransferBag bag)
    {
        this.host=host;this.campaign=campaign;this.bag=bag??throw new ArgumentNullException(nameof(bag));
        book=new TransferBook(bepInExRoot,campaign,token,host,bootstrap);
        try
        {
            // Reuse the authenticated nonce/sequence transport; legacy 0.9.6/7 peers cannot negotiate this key.
            var derived=HMACSHA256.HashData(Convert.FromHexString(token),Encoding.ASCII.GetBytes("Hero/repeat-stash/0.9.8/"+campaign.ToString("N")));
            wire=new WithdrawalWire(host,ipv4,port,Convert.ToHexString(derived.AsSpan(0,16)),campaign);
            CryptographicOperations.ZeroMemory(derived);
        }
        catch {book.Dispose();throw;}
    }
    internal bool Ready => fault==null && wire.Ready && (host || peerView!=null);
    internal bool Pending => OpenLocal || (host ? book.Active!=null : peerView?.Quantity>0);
    private bool OpenLocal => book.Image.Local is {Step:not (LocalStep.Complete or LocalStep.Rejected)};
    internal long Revision => host?book.Revision:peerView?.Revision??0;
    internal int Available => host?book.Available:peerView?.Available??0;
    internal int Reserved => host ? (book.Active?.Request is {Deposit:false} t?t.Quantity:0) :
        (peerView?.Direction=="W"?peerView.Quantity:0);
    internal int? LocalCount => bag.Count;
    internal string ItemName => bag is IStashItemName n && !string.IsNullOrWhiteSpace(n.ItemName)?n.ItemName:"Revival Pill";
    internal string PendingText
    {
        get
        {
            if(fault!=null)return "Transfer held: "+fault;
            var l=book.Image.Local;
            if(OpenLocal)
            {
                string reason=l.Step switch {
                    LocalStep.Requested=>l.Request.Intent.Writer!=bag.ProcessId?
                        "original requesting process exited; pending receipt held":"awaiting Host reservation",
                    LocalStep.Armed=>"native change armed without completion proof; receipt held",
                    LocalStep.Applied=>l.Request.Intent.Writer!=bag.ProcessId && l.Replay!=bag.ProcessId ?
                        "inventory proof unresolved; reservation held":"waiting for native Save0",
                    LocalStep.Saved=>"restart this game and load the saved slot to confirm",
                    _=>"awaiting authoritative receipt"};
                return l.Request.Description+" — "+reason;
            }
            if(host && book.Active!=null)return book.Active.Request.Description+" pending";
            if(!host && peerView?.Quantity>0)
                return $"{(peerView.Actor=="H"?"Host":"Join")} {(peerView.Direction=="D"?"deposit":"withdrawal")} × {peerView.Quantity} pending";
            return notice;
        }
    }
    internal string Status => fault!=null?"Held":!Ready?"Waiting for paired 0.9.8 peer":"Synchronized";

    internal bool CanRequest(bool deposit,int quantity,out string reason)
    {
        reason=fault;
        if(reason==null && !Ready)reason="Waiting for synchronized peer";
        if(reason==null && Pending)reason="Finish the pending transfer first";
        if(reason==null && quantity is <1 or >Transfer.Limit)reason="Choose a valid quantity";
        if(reason==null && !deposit && quantity>Available)reason="Insufficient available stash quantity";
        if(reason==null && deposit && quantity>Transfer.Limit-Available)reason="Stash is full";
        if(reason==null && bag is INativeEligibility e && !e.CanPrepare(deposit,quantity,out reason))
            reason??="Native inventory unavailable";
        if(reason==null)
        {
            var count=LocalCount;
            if(count==null)reason="Load a controllable native save";
            else if(deposit && quantity>count)reason="Insufficient personal inventory";
        }
        return reason==null;
    }
    internal bool Request(bool deposit,int quantity)
    {
        if(!CanRequest(deposit,quantity,out var reason)){notice=reason;return false;}
        BagIntent intent;
        try {intent=bag.Prepare(deposit,quantity);}
        catch(Exception e){notice=e.Message;return false;}
        var t=new Transfer(Guid.NewGuid(),host,deposit,quantity,Revision,intent);
        if(!t.Valid || intent.Writer!=bag.ProcessId){notice="Invalid native checkpoint";return false;}
        try
        {
            book.Local(new LocalTransfer(t,LocalStep.Requested,Guid.Empty,null));
            notice=null;ResetProof(t.Id);Log("INTENT",t);
            return true;
        }
        catch(Exception e){Fail(e);return false;}
    }

    internal void Tick()
    {
        if(fault!=null)return;
        try
        {
            wire.Tick(campaign);
            if(!wire.Ready){peerView=null;peerCommand=null;announced=false;return;}
            while(wire.TryRead(out var m))
            {
                if(host){var cmd=ParseCommand(m);if(cmd!=null)peerCommand=cmd;}
                else ReceiveView(m);
            }
            if(!host && peerView==null)return;
            if(!announced){announced=true;Trace?.Invoke($"STASH98 READY role={(host?"Host":"Join")} campaign={campaign:N}");}
            var l=book.Image.Local;
            if(l!=null && l.Request.Id!=checkedReceipt)ResetProof(l.Request.Id);
            AdvanceNative();
            var local=LocalCommand();
            if(host)
            {
                if(local!=null)Respond(local,true);
                var answer=peerCommand==null?null:Respond(peerCommand,false);
                Publish(peerCommand?.Transfer.Id??campaign,answer);
            }
            else if(local!=null)
            {
                var verb=local.Kind=="V"?WithdrawalVerb.Proof:WithdrawalVerb.Request;
                wire.Set(verb,local.Transfer.Id,PackCommand(local));
            }
            else wire.Clear();
        }
        catch(Exception e){Fail(e);}
    }

    private void ResetProof(Guid id){checkedReceipt=id;nextProof=0;freshProof=replayRequest=Guid.Empty;}
    private void AdvanceNative()
    {
        var l=book.Image.Local;
        if(l==null || !OpenLocal)return;
        var t=l.Request;
        if(l.Step==LocalStep.Applied)
        {
            var writer=l.Replay==Guid.Empty?t.Intent.Writer:l.Replay;
            if(bag.ProcessId==writer)
            {
                var saved=bag.Saved(t.Id);
                if(saved==null)return;
                if(!t.Accepts(saved))throw new InvalidDataException("Native saved inventory differs from receipt");
                book.Local(l with {Step=LocalStep.Saved,Save=saved});Log("SAVED",t);
            }
            else if(!t.Deposit && l.Replay==Guid.Empty && replayRequest==Guid.Empty && Environment.TickCount64>=nextProof)
            {
                nextProof=Environment.TickCount64+1500;
                try {if(bag.Prepare(false,t.Quantity)==(t.Intent with {Writer=bag.ProcessId})) replayRequest=bag.ProcessId;}
                catch(InvalidOperationException){} // Title, load in progress or an ineligible/ambiguous bag.
            }
        }
        if(l.Step==LocalStep.Saved && bag.ProcessId!=t.Intent.Writer && bag.ProcessId!=l.Replay && Environment.TickCount64>=nextProof)
        {
            nextProof=Environment.TickCount64+1000;
            var expected=l.Replay==Guid.Empty?t.Intent:t.Intent with {Writer=l.Replay};
            freshProof=bag.VerifyFresh(expected,l.Save)?bag.ProcessId:Guid.Empty;
        }
    }
    private Command LocalCommand()
    {
        var l=book.Image.Local;
        if(l==null)return null;
        if(l.Step==LocalStep.Requested) return new Command(l.Request,"Q",Guid.Empty,null,Guid.Empty);
        if(l.Step==LocalStep.Applied && replayRequest!=Guid.Empty && l.Replay==Guid.Empty)
            return new Command(l.Request,"R",replayRequest,null,Guid.Empty);
        if(l.Step==LocalStep.Saved)
            return new Command(l.Request,"V",l.Replay==Guid.Empty?l.Request.Intent.Writer:l.Replay,l.Save,freshProof);
        return null;
    }
    private static string PackCommand(Command c) => c.Kind+"|"+c.Transfer.Pack()+(c.Kind switch{
        "R"=>"|"+c.Writer.ToString("N"),
        "V"=>"|"+c.Writer.ToString("N")+"|"+c.Save.Slot+"|"+c.Fresh.ToString("N"),_=>""});
    private static Command ParseCommand(WithdrawalMessage m)
    {
        var p=m.Payload.Split('|');
        if(p.Length<2)return null;
        Transfer t;
        try{t=Transfer.Unpack(m.Receipt,p[1]);}catch(InvalidDataException){return null;}
        if(t.Host)return null;
        if(m.Verb==WithdrawalVerb.Request && p.Length==2 && p[0]=="Q")return new Command(t,"Q",Guid.Empty,null,Guid.Empty);
        if(m.Verb==WithdrawalVerb.Request && p.Length==3 && p[0]=="R" && Transfer.IdText(p[2],out var replay))
            return new Command(t,"R",replay,null,Guid.Empty);
        if(m.Verb==WithdrawalVerb.Proof && p.Length==5 && p[0]=="V" && Transfer.IdText(p[2],out var writer) &&
            Transfer.Hash(p[3]) && Guid.TryParseExact(p[4],"N",out var fresh))
            return new Command(t,"V",writer,new BagSave(p[3],t.Intent.After),fresh);
        return null;
    }
    // Replies always carry the exact original intent. A late reply cannot act on a successor receipt.
    private string Respond(Command c,bool local)
    {
        var t=c.Transfer;
        var r=book.Find(t.Id);
        string answer=null;
        if(r==null && c.Kind=="Q")
        {
            string why=book.Refusal(t);
            if(why==null){book.Reserve(t);r=book.Find(t.Id);Log("RESERVED",t);}
            else answer="X|"+t.Pack()+"|"+why;
        }
        if(r!=null && r.Request==t)
        {
            if(c.Kind=="R" && r.VerifiedBy==Guid.Empty && !t.Deposit && r.Save==null && c.Writer!=t.Intent.Writer)
            {
                if(r.Replay==Guid.Empty){book.Replay(t.Id,c.Writer);Log("REPLAY",t);r=book.Find(t.Id);}
                if(r.Replay==c.Writer)answer="P|"+t.Pack()+"|"+c.Writer.ToString("N");
            }
            if(c.Kind=="Q" && r.Replay==Guid.Empty && r.Save==null && r.VerifiedBy==Guid.Empty)
                answer="P|"+t.Pack()+"|"+t.Intent.Writer.ToString("N");
            if(c.Kind=="V" && t.Accepts(c.Save) && c.Writer==(r.Replay==Guid.Empty?t.Intent.Writer:r.Replay))
            {
                if(r.Save==null){book.Seal(t.Id,c.Writer,c.Save);Log("SEALED",t);r=book.Find(t.Id);}
                if(r.Save==c.Save && c.Fresh!=Guid.Empty && c.Fresh!=t.Intent.Writer && c.Fresh!=r.Replay)
                {
                    if(r.VerifiedBy==Guid.Empty){book.Commit(t.Id,c.Save,c.Fresh);Log("FINAL",t);r=book.Find(t.Id);}
                    answer="F|"+t.Pack()+"|"+c.Save.Slot+"|"+c.Writer.ToString("N");
                }
            }
        }
        if(local && answer!=null)Act(t.Id,answer);
        return answer;
    }
    private void Act(Guid id,string answer)
    {
        var l=book.Image.Local;
        if(l==null || l.Request.Id!=id)return;
        var t=l.Request;var p=answer.Split('|');
        if(p.Length<3 || p[1]!=t.Pack())return;
        if(p[0]=="X" && p.Length==3 && l.Step==LocalStep.Requested)
        {book.Local(l with{Step=LocalStep.Rejected});notice=p[2];Log("REJECT",t);return;}
        Guid writer=l.Replay==Guid.Empty?t.Intent.Writer:l.Replay;
        if(p[0]=="F" && p.Length==4 && l.Step==LocalStep.Saved && p[2]==l.Save.Slot && p[3]==writer.ToString("N"))
        {book.Local(l with{Step=LocalStep.Complete});notice="Transfer committed";Log("ACK",t);return;}
        if(p[0]!="P" || p.Length!=3 || !Transfer.IdText(p[2],out var permit) || permit!=bag.ProcessId)return;
        bool replay=l.Step==LocalStep.Applied && !t.Deposit && l.Replay==Guid.Empty && replayRequest==permit;
        if(!replay && (l.Step!=LocalStep.Requested || permit!=t.Intent.Writer))return;
        var expected=t.Intent with{Writer=permit};
        if(bag.Prepare(t.Deposit,t.Quantity)!=expected)throw new InvalidOperationException("Native preimage changed after reservation");
        var armed=l with {Step=LocalStep.Armed,Replay=replay?permit:Guid.Empty};
        book.Local(armed);Log("ARMED",t);
        bool recorded=false;
        bag.Apply(t.Id,t.Deposit,t.Quantity,expected,()=>
        {
            if(recorded || book.Image.Local!=armed)throw new InvalidOperationException("Duplicate or unexpected native transfer callback");
            book.Local(armed with{Step=LocalStep.Applied});
            recorded=true;
            Log("APPLIED",t);
            DurableApplied(t.Id);
        });
        if(!recorded)throw new InvalidOperationException("Native adapter omitted its verified inventory boundary");
    }
    // A test observer can terminate its own disposable game exactly after the journal
    // is durable. A native manual save has not started when this boundary fires.
    internal static event Action<Guid> AppliedBeforeSave;
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void DurableApplied(Guid receiptId) => AppliedBeforeSave?.Invoke(receiptId);
    private void Publish(Guid id,string answer)
    {
        var active=book.Active?.Request;
        string actor=active==null?"-":active.Host?"H":"J";
        string op=active==null?"-":active.Deposit?"D":"W";
        string header=FormattableString.Invariant($"{book.Revision}:{book.Available}:{actor}:{op}:{active?.Quantity??0}");
        wire.Set(WithdrawalVerb.Permit,id,header+";"+(answer??""));
    }
    private void ReceiveView(WithdrawalMessage m)
    {
        if(m.Verb!=WithdrawalVerb.Permit)return;
        int cut=m.Payload.IndexOf(';');
        if(cut<0)return;
        var p=m.Payload[..cut].Split(':');
        if(p.Length!=5 || !long.TryParse(p[0],NumberStyles.None,CultureInfo.InvariantCulture,out long rev) || rev<1 ||
            !int.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out int available) || available is <0 or >Transfer.Limit ||
            !int.TryParse(p[4],NumberStyles.None,CultureInfo.InvariantCulture,out int qty) || qty is <0 or >Transfer.Limit ||
            !(qty==0?p[2]=="-" && p[3]=="-":p[2] is "H" or "J" && p[3] is "D" or "W"))return;
        var local=book.Image.Local;
        if(local!=null && rev<local.Request.AtRevision+(local.Step==LocalStep.Complete?2:0))
            throw new InvalidDataException("Host ledger predates the local receipt");
        if(peerView!=null && rev<peerView.Revision)throw new InvalidDataException("Host ledger revision decreased");
        peerView=new View(rev,available,p[2],p[3],qty);
        if(cut+1<m.Payload.Length)Act(m.Receipt,m.Payload[(cut+1)..]);
    }
    private void Log(string step,Transfer t) => Trace?.Invoke($"STASH98 {step} id={t.Id:N} role={(t.Host?"Host":"Join")} item={Transfer.Item} quantity={t.Quantity} deposit={t.Deposit} revision={Revision} available={Available} reserved={Reserved}");
    private void Fail(Exception e){fault=e.Message;wire.Clear();Trace?.Invoke("STASH98 HOLD "+fault);}
    public void Dispose(){wire.Dispose();book.Dispose();}
}
