using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Logging;
using HerosAdventureCoop.Stash;

namespace HerosAdventureCoop;

internal static class WithdrawalRuntime
{
    private enum Phase { Requested, Armed, Added, Saved, Complete }
    private sealed record Entry(Guid Id, Guid Origin, string BeforeSlot, string BeforeBag, string AfterBag,
        Phase Stage, string SavedSlot, Guid ReplayProcess = default);
    private static WithdrawalWire wire;
    private static StashLedger ledger;
    private static Entry journal;
    private static ManualLogSource log;
    private static Guid recipient;
    private static byte[] journalKey;
    private static string path;
    private static FileStream lease;
    private static bool host, held, freshVerified, negotiated, replayRequested;
    private static long nextCheck;
    internal static string BeforeSlot => journal?.BeforeSlot;
    internal static bool Ready => wire?.Ready == true && !held;
    internal static event Action<string,Guid> ObservedBoundary;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void Boundary(string point, Guid receipt)
    {
        log.LogInfo($"WITHDRAW BOUNDARY point={point} id={receipt:N}");
        ObservedBoundary?.Invoke(point,receipt);
    }

    internal static void Start(ManualLogSource logger, bool isHost, string ip, int port, Guid campaign, string token, StashLedger store)
    {
        host = isHost;
        ledger = store;
        log = logger;
        journalKey = HMACSHA256.HashData(Convert.FromHexString(token), Encoding.ASCII.GetBytes("withdraw/recipient/1/" + campaign.ToString("N")));
        recipient = new Guid(HMACSHA256.HashData(journalKey, Encoding.ASCII.GetBytes("single paired Join")).AsSpan(0,16));
        if (!host)
        {
            string folder = Path.Combine(Paths.BepInExRootPath, "coop-withdrawal-v1", campaign.ToString("N"));
            for (var d = new DirectoryInfo(folder); d != null; d = d.Parent)
                if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked recipient journal");
            Directory.CreateDirectory(folder);
            string owner = Path.Combine(folder,"recipient.lock");
            path = Path.Combine(folder,"recipient.bin");
            foreach (string file in new[]{owner,path})
                if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked recipient journal file");
            lease = new FileStream(owner, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (File.Exists(path)) journal = Read();
        }
        wire = new WithdrawalWire(host,ip,port,token,campaign);
        log.LogInfo($"WITHDRAW READY mode={(host?"Host":"Join")} actor={recipient:N} port={port} phase={journal?.Stage.ToString()??"None"}");
    }

    private static string Common(Guid origin, string slot, string before, string after) =>
        $"23204|1|{recipient:N}|{origin:N}|{slot}|{before}|{after}";
    private static string Common(Entry e) => Common(e.Origin,e.BeforeSlot,e.BeforeBag,e.AfterBag);
    private static string ReplayRequest(Entry e) => Common(e)+"|replay|"+NativeDeposit.ProcessId.ToString("N");
    private static string GrantProof(Entry e) => e.ReplayProcess == Guid.Empty ? "" : "|"+e.ReplayProcess.ToString("N");
    private static bool Hash(string s) => s?.Length==64 && s.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool Id(string s,out Guid g) => Guid.TryParseExact(s,"N",out g) && g!=Guid.Empty;

    private static Entry Read()
    {
        var info = new FileInfo(path);
        if (info.Length < 32 || info.Length > 1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Unexpected recipient journal");
        byte[] bytes = File.ReadAllBytes(path);
        var body = bytes.AsSpan(32);
        if (!CryptographicOperations.FixedTimeEquals(bytes.AsSpan(0,32),HMACSHA256.HashData(journalKey,body)))
            throw new InvalidDataException("Recipient journal authentication failed");
        string[] p = Encoding.ASCII.GetString(body).Split('|');
        bool recovery = p.Length == 9 && p[0] == "2";
        if ((!recovery && (p.Length != 8 || p[0] != "1")) || !Id(p[1],out var id) || !Id(p[2],out var origin) ||
            !Hash(p[3]) || !Hash(p[4]) || !Hash(p[5]) || p[4] == p[5] ||
            !Enum.TryParse<Phase>(p[6],out var phase) || !Enum.IsDefined(typeof(Phase),phase) || phase.ToString() != p[6] ||
            (phase >= Phase.Saved ? !Hash(p[7]) || p[7]==p[3] : p[7].Length!=0))
            throw new InvalidDataException("Unexpected recipient proof");
        Guid replay = Guid.Empty;
        if (recovery && (!Id(p[8],out replay) || replay == origin || phase == Phase.Requested))
            throw new InvalidDataException("Invalid recipient replay identity");
        return new Entry(id,origin,p[3],p[4],p[5],phase,p[7],replay);
    }

    private static void Store(Entry next)
    {
        if (journal == null ? File.Exists(path) : !File.Exists(path) || Read()!=journal)
            throw new IOException("Recipient journal changed externally");
        string version = next.ReplayProcess == Guid.Empty ? "1" : "2";
        var body = Encoding.ASCII.GetBytes($"{version}|{next.Id:N}|{next.Origin:N}|{next.BeforeSlot}|{next.BeforeBag}|{next.AfterBag}|{next.Stage}|{next.SavedSlot}{GrantProof(next)}");
        var mac = HMACSHA256.HashData(journalKey,body);
        string tmp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
        { f.Write(mac); f.Write(body); f.Flush(true); }
        if (journal==null) File.Move(tmp,path); else File.Replace(tmp,path,null);
        if (Read()!=next) throw new IOException("Recipient journal readback mismatch");
        journal = next;
        log.LogInfo($"WITHDRAW JOURNAL id={next.Id:N} phase={next.Stage} origin={next.Origin:N} slot={next.BeforeSlot} before={next.BeforeBag} after={next.AfterBag} saved={next.SavedSlot}");
    }

    internal static void Request()
    {
        if (host) return;
        if (!Ready) { log.LogWarning("WITHDRAW REFUSED write capability unavailable"); return; }
        try
        {
            if (journal != null) { log.LogWarning($"WITHDRAW REFUSED existing={journal.Stage} id={journal.Id:N}"); return; }
            var b = NativeDeposit.WithdrawalPreimage();
            Store(new Entry(Guid.NewGuid(),NativeDeposit.ProcessId,b.Slot,b.Before,b.After,Phase.Requested,""));
        }
        catch(Exception e) { log.LogWarning("WITHDRAW request refused "+e.Message); }
    }

    internal static void Added(string hash)
    {
        if (journal?.Stage != Phase.Armed || hash != journal.AfterBag) throw new InvalidOperationException("Native add disagrees with armed receipt");
        Store(journal with {Stage=Phase.Added});
        Boundary("added-before-save",journal.Id);
    }

    internal static void Saved(string bag,string slot)
    {
        if (journal?.Stage!=Phase.Added || !Hash(slot) || slot==journal.BeforeSlot || bag!=journal.AfterBag)
            throw new InvalidOperationException("Native save disagrees with grant");
        Store(journal with {Stage=Phase.Saved,SavedSlot=slot});
        Boundary("saved-before-proof",journal.Id);
    }

    internal static void Tick(Guid session)
    {
        if(wire==null || held)return;
        try
        {
            wire.Tick(session);
            if(negotiated!=wire.Ready)
            {
                negotiated=wire.Ready;
                log.LogInfo($"WITHDRAW NEGOTIATED role={(host?"Host":"Join")} session={session:N} ready={negotiated}");
            }
            if (!wire.Ready) return;
            while(wire.TryRead(out var message))
                if(host) ReceiveHost(message); else ReceiveJoin(message);
            if(host || journal==null) return;
            var e=journal;
            if(e.Stage==Phase.Requested)
                wire.Set(WithdrawalVerb.Request,e.Id,Common(e));
            else if(e.Stage==Phase.Added && e.ReplayProcess==Guid.Empty && NativeDeposit.ProcessId!=e.Origin)
            {
                if(!replayRequested && Environment.TickCount64>=nextCheck)
                {
                    nextCheck=Environment.TickCount64+1500;
                    // The game can still be at its title screen with a connected peer.
                    // Wait for a complete native load, a controllable player and a matching bag.
                    try
                    {
                        var b=NativeDeposit.WithdrawalPreimage();
                        if(b.Slot!=e.BeforeSlot || b.Before!=e.BeforeBag || b.After!=e.AfterBag)
                            throw new InvalidDataException("Loaded Join checkpoint differs from the original grant preimage");
                        replayRequested=true;
                        log.LogInfo($"WITHDRAW REPLAY PREIMAGE id={e.Id:N} origin={e.Origin:N} process={NativeDeposit.ProcessId:N} slot={b.Slot} bag={b.Before}");
                    }
                    catch(InvalidOperationException) { return; }
                }
                if(replayRequested) wire.Set(WithdrawalVerb.Request,e.Id,ReplayRequest(e));
            }
            else if(e.Stage==Phase.Saved)
            {
                var current = NativeDeposit.ProcessId;
                // Sampling the native bag and acquiring the 16 regular files is bounded.
                bool freshProcess = current!=e.Origin && current!=e.ReplayProcess;
                if(freshProcess && Environment.TickCount64>=nextCheck)
                { nextCheck=Environment.TickCount64+1500; freshVerified=NativeDeposit.MatchingFreshLoad(e.SavedSlot,e.AfterBag); }
                string fresh = freshProcess && freshVerified ? current.ToString("N") : "-";
                wire.Set(WithdrawalVerb.Proof,e.Id,Common(e)+"|"+e.SavedSlot+"|"+fresh+GrantProof(e));
            }
            else wire.Clear();
        }
        catch(Exception e) { held=true;wire.Clear();log.LogWarning("WITHDRAW HOLD "+e.Message); }
    }

    private static bool WriterMatches(WithdrawalReceipt r, string[] p) =>
        r.ReplayProcess==Guid.Empty ? p.Length==9 : p.Length==10 && p[9]==r.ReplayProcess.ToString("N");

    private static string FinalProof(WithdrawalReceipt r,string common) =>
        common+"|"+r.SavedSlot+(r.ReplayProcess==Guid.Empty ? "" : "|"+r.ReplayProcess.ToString("N"));

    private static void ReceiveHost(WithdrawalMessage m)
    {
        var p = m.Payload.Split('|');
        if (p.Length<7 || p[0]!="23204" || p[1]!="1" || p[2]!=recipient.ToString("N") ||
            !Id(p[3],out var origin) || !Hash(p[4]) || !Hash(p[5]) || !Hash(p[6]) || p[5]==p[6]) return;
        var r = ledger.Withdrawal;
        if (!NativeDeposit.VerifiedCommittedLoad)
        {
            // Re-acknowledge only the existing immutable completion. Never reserve,
            // authorize or advance a receipt from a successor-slot bag comparison.
            if (!NativeDeposit.VerifiedTerminalReadOnly || r?.Phase!=WithdrawalPhase.Finalized ||
                m.Verb!=WithdrawalVerb.Proof || !WriterMatches(r,p) || r.Id!=m.Receipt || r.Recipient!=recipient ||
                r.OriginProcess!=origin || r.BeforeSlot!=p[4] || r.BeforeBag!=p[5] || r.AfterBag!=p[6] ||
                r.SavedSlot!=p[7] || !Id(p[8],out var repeat) || repeat==origin || repeat==r.ReplayProcess) return;
            wire.Set(WithdrawalVerb.Final,r.Id,FinalProof(r,Common(origin,p[4],p[5],p[6])));
            return;
        }
        if (m.Verb==WithdrawalVerb.Request && p.Length==7 && r==null)
        {
            Boundary("before-reserve",m.Receipt);
            if(!ledger.Reserve(m.Receipt,recipient,origin,p[4],p[5],p[6])) return;
            r = ledger.Withdrawal;
            log.LogInfo($"WITHDRAW RESERVED id={r.Id:N} actor={recipient:N} available={ledger.Available} reserved={ledger.Reserved} revision={ledger.Snapshot.Revision}");
            Boundary("reserved-before-permit",r.Id);
        }
        if(r==null || r.Id!=m.Receipt || r.Recipient!=recipient || r.OriginProcess!=origin ||
            r.BeforeSlot!=p[4] || r.BeforeBag!=p[5] || r.AfterBag!=p[6]) return;
        string common = Common(origin,p[4],p[5],p[6]);
        if(m.Verb==WithdrawalVerb.Request && p.Length==9 && p[7]=="replay" && Id(p[8],out var replay) &&
            r.Phase==WithdrawalPhase.Reserved)
        {
            if(!ledger.AuthorizeReplay(r.Id,recipient,origin,p[4],p[5],p[6],replay)) return;
            if(r.ReplayProcess==Guid.Empty)
                log.LogInfo($"WITHDRAW REPLAY AUTHORIZED id={r.Id:N} origin={origin:N} process={replay:N} available={ledger.Available} reserved={ledger.Reserved}");
            wire.Set(WithdrawalVerb.Permit,r.Id,m.Payload);
            return;
        }
        if(m.Verb==WithdrawalVerb.Request && p.Length==7 && r.Phase==WithdrawalPhase.Reserved && r.ReplayProcess==Guid.Empty)
        { wire.Set(WithdrawalVerb.Permit,r.Id,common);return; }
        if(m.Verb!=WithdrawalVerb.Proof || !WriterMatches(r,p) || !Hash(p[7]) || p[7]==r.BeforeSlot) return;
        if(r.Phase==WithdrawalPhase.Reserved)
        {
            Guid writer = r.ReplayProcess==Guid.Empty ? origin : r.ReplayProcess;
            if(!ledger.SealWithdrawalSave(r.Id,recipient,writer,r.AfterBag,p[7])) return;
            r=ledger.Withdrawal;
            log.LogInfo($"WITHDRAW SEALED id={r.Id:N} slot={r.SavedSlot} reserved={ledger.Reserved}");
            wire.Clear();
        }
        if(r.SavedSlot!=p[7] || !Id(p[8],out var fresh) || fresh==origin || fresh==r.ReplayProcess) return;
        if(r.Phase==WithdrawalPhase.Saved)
        {
            if(!ledger.FinalizeWithdrawal(r.Id,recipient,fresh,r.AfterBag,p[7])) return;
            r=ledger.Withdrawal;
            log.LogInfo($"WITHDRAW FINALIZED id={r.Id:N} fresh={fresh:N} available={ledger.Available} reserved={ledger.Reserved} finalized={ledger.Finalized} revision={ledger.Snapshot.Revision}");
            Boundary("finalized-before-ack",r.Id);
        }
        if(r.Phase==WithdrawalPhase.Finalized)
            wire.Set(WithdrawalVerb.Final,r.Id,FinalProof(r,common));
    }

    private static void ReceiveJoin(WithdrawalMessage m)
    {
        var e=journal;
        if(e==null || m.Receipt!=e.Id)return;
        if(m.Verb==WithdrawalVerb.Final && e.Stage==Phase.Saved && m.Payload==Common(e)+"|"+e.SavedSlot+GrantProof(e))
        { Store(e with {Stage=Phase.Complete});wire.Clear();return; }
        if(m.Verb!=WithdrawalVerb.Permit) return;
        bool replay = e.Stage==Phase.Added && e.ReplayProcess==Guid.Empty && NativeDeposit.ProcessId!=e.Origin &&
            replayRequested && m.Payload==ReplayRequest(e);
        bool original = e.Stage==Phase.Requested && m.Payload==Common(e) && NativeDeposit.ProcessId==e.Origin;
        if(!replay && !original) return;
        var current=NativeDeposit.WithdrawalPreimage();
        if(current.Slot!=e.BeforeSlot || current.Before!=e.BeforeBag || current.After!=e.AfterBag)
            throw new InvalidOperationException("Reserved preimage no longer matches active Join");
        Store(e with {Stage=Phase.Armed,ReplayProcess=replay ? NativeDeposit.ProcessId : Guid.Empty});
        if(replay)
            log.LogInfo($"WITHDRAW REPLAY ARMED id={e.Id:N} origin={e.Origin:N} process={NativeDeposit.ProcessId:N}");
        wire.Clear();
        NativeDeposit.AddAndSave(e.BeforeSlot,e.BeforeBag,e.AfterBag);
    }

    internal static void Stop()
    {
        wire?.Dispose();wire=null;
        lease?.Dispose();lease=null;
        ledger=null;journal=null;
        held=freshVerified=negotiated=replayRequested=false;nextCheck=0;
    }
}
