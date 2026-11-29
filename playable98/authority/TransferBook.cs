using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HerosAdventureCoop.Stash;

internal enum LocalStep { Requested, Armed, Applied, Saved, Complete, Rejected }
internal sealed record LocalTransfer(Transfer Request, LocalStep Step, Guid Replay, BagSave Save);
internal sealed record HostTransfer(Transfer Request, Guid Replay, BagSave Save, Guid VerifiedBy);
internal sealed record TransferImage(HostTransfer[] History, LocalTransfer Local);

internal sealed class TransferBook : IDisposable
{
    private const int MaxEntries = 8192, MaxBytes = 8 * 1024 * 1024;
    private readonly FileStream lease;
    private readonly byte[] key;
    private readonly bool host;
    private readonly string path;
    private byte[] signature;
    internal TransferImage Image {get; private set;}
    internal int Available {get; private set;}
    internal long Revision {get; private set;}
    internal HostTransfer Active => Image.History.LastOrDefault() is { VerifiedBy: var who } t && who == Guid.Empty ? t : null;

    internal TransferBook(string bepRoot, Guid campaign, string token, bool host, bool bootstrap)
    {
        if (campaign==Guid.Empty || token?.Length!=32 || !token.All(Uri.IsHexDigit) || !Path.IsPathFullyQualified(bepRoot))
            throw new ArgumentException("Incomplete campaign identity");
        this.host=host;
        string name=campaign.ToString("N");
        string dir=Path.Combine(bepRoot,"coop-stash-v098");
        CheckPath(dir);
        foreach (string old in new[]{"coop-stash","coop-stash-deposit-v1","coop-withdrawal-v1"})
        {
            var prior=Path.Combine(bepRoot,old);
            if (Directory.Exists(Path.Combine(prior,name)) || File.Exists(Path.Combine(prior,name+".owner")))
                throw new IOException("This campaign has a previous stash format. Preserve it and select a new campaign.");
        }
        Directory.CreateDirectory(dir);
        string guard=Path.Combine(dir,name+".lock");
        path=Path.Combine(dir,name+".bin");
        CheckPath(guard);
        CheckPath(path);
        bool create=!File.Exists(guard);
        if (create && (File.Exists(path) || host && !bootstrap)) throw new IOException("Missing campaign ownership record");
        key=HMACSHA256.HashData(Convert.FromHexString(token),Encoding.UTF8.GetBytes("HAST/098/book/"+name+"/"+host+"/"+Path.GetFullPath(dir).ToUpperInvariant()));
        lease=new FileStream(guard,create?FileMode.CreateNew:FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        try
        {
            if(lease.Length!=0) throw new IOException("Unknown campaign ownership file");
            if (create) Write(new TransferImage(Array.Empty<HostTransfer>(),null));
            else
            {
                byte[] body=Read(out signature);
                Install(JsonSerializer.Deserialize<TransferImage>(body));
            }
        }
        catch { Dispose(); throw; }
    }

    private static void CheckPath(string path)
    {
        for (string p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p))
            if ((Directory.Exists(p)||File.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Linked stash storage");
    }
    private byte[] Read(out byte[] tag)
    {
        CheckPath(path);
        var file=new FileInfo(path);
        if (!file.Exists || file.Length is <=32 or >MaxBytes) throw new IOException("Missing or invalid stash book");
        byte[] bytes=File.ReadAllBytes(path);
        tag=bytes[..32];
        byte[] body=bytes[32..];
        if (!CryptographicOperations.FixedTimeEquals(tag,HMACSHA256.HashData(key,body))) throw new IOException("Stash book authentication failed");
        return body;
    }
    private void Install(TransferImage image)
    {
        if (image?.History==null || image.History.Length>MaxEntries || !host && image.History.Length!=0)
            throw new InvalidDataException("Invalid campaign history");
        var ids=new HashSet<Guid>();
        var checkpoints=new Dictionary<bool,HostTransfer>();
        int available=0; long rev=1;
        for(int i=0;i<image.History.Length;i++)
        {
            var r=image.History[i];var t=r?.Request;
            if(t?.Valid!=true || !ids.Add(t.Id) || t.AtRevision!=rev || r.Replay==t.Intent.Writer ||
                (r.Replay!=Guid.Empty && t.Deposit) || (r.Save!=null && !t.Accepts(r.Save)))
                throw new InvalidDataException("Invalid authoritative receipt");
            if(checkpoints.TryGetValue(t.Host,out var prior) &&
                (t.Intent.Slot!=prior.Save.Slot || t.Intent.Before!=prior.Save.Bag))
                throw new InvalidDataException("Stale actor checkpoint");
            if(!t.Deposit) available-=t.Quantity;
            if(available<0 || (t.Deposit && available>Transfer.Limit-t.Quantity)) throw new InvalidDataException("Invalid campaign balance");
            rev++;
            if(r.VerifiedBy!=Guid.Empty)
            {
                if(r.Save==null || r.VerifiedBy==t.Intent.Writer || r.VerifiedBy==r.Replay) throw new InvalidDataException("Invalid fresh-process certificate");
                if(t.Deposit) available+=t.Quantity;
                checkpoints[t.Host]=r;
                rev++;
            }
            else if(i!=image.History.Length-1) throw new InvalidDataException("Multiple open transfers");
        }
        var l=image.Local;
        if(l!=null && (l.Request?.Valid!=true || l.Request.Host!=host || !Enum.IsDefined(typeof(LocalStep),l.Step) ||
            l.Replay==l.Request.Intent.Writer || l.Replay!=Guid.Empty && l.Request.Deposit ||
            (l.Step is LocalStep.Saved or LocalStep.Complete ? !l.Request.Accepts(l.Save) : l.Save!=null)))
            throw new InvalidDataException("Invalid native transfer journal");
        Image=image;Available=available;Revision=rev;
    }
    private void Write(TransferImage image)
    {
        if(signature!=null)
        {
            Read(out var current);
            if(!CryptographicOperations.FixedTimeEquals(signature,current)) throw new IOException("Stash book changed outside this session");
        }
        else if(File.Exists(path)) throw new IOException("Unexpected existing stash book");
        byte[] body=JsonSerializer.SerializeToUtf8Bytes(image);
        if(body.Length+32>MaxBytes) throw new IOException("Campaign receipt history is full");
        var tag=HMACSHA256.HashData(key,body);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough))
        { f.Write(tag);f.Write(body);f.Flush(true); }
        Publish(tmp,tag);
        byte[] after=Read(out var changed);
        if(!after.AsSpan().SequenceEqual(body))throw new IOException("Stash book readback mismatch");
        Install(image);
        signature=changed;
    }
    private void Publish(string tmp,byte[] wanted)
    {
        if(signature==null){File.Move(tmp,path);return;}
        for(int attempt=0;;attempt++)
        {
            try
            {
                // Both files live in the same role-owned directory. A same-volume rename
                // with replacement publishes the already-flushed file in one operation.
                File.Move(tmp,path,true);
                return;
            }
            catch(IOException e) when(attempt<3 && (e.HResult&65535) is 32 or 33 or 1175 or 1176)
            {
                Read(out var found);
                if(CryptographicOperations.FixedTimeEquals(wanted,found))return;
                if(!CryptographicOperations.FixedTimeEquals(signature,found) || !File.Exists(tmp))throw;
                System.Threading.Thread.Sleep(10 << attempt);
            }
        }
    }
    internal void Local(LocalTransfer journal) => Write(Image with { Local=journal });
    internal HostTransfer Find(Guid id) => Image.History.LastOrDefault(r=>r.Request.Id==id);
    internal string Refusal(Transfer t)
    {
        if(!t.Valid || t.AtRevision!=Revision) return "Stash revision changed; select again";
        if(Active!=null) return "Another transfer is pending";
        if(Image.History.Length>=MaxEntries) return "Campaign receipt history is full";
        if(t.Deposit ? t.Quantity>Transfer.Limit-Available : t.Quantity>Available) return "Stash quantity unavailable";
        var last=Image.History.LastOrDefault(r=>r.Request.Host==t.Host);
        if(last!=null && (last.Save.Slot!=t.Intent.Slot || last.Save.Bag!=t.Intent.Before)) return "Native save differs from the last verified inventory";
        return null;
    }
    internal void Reserve(Transfer t)
    {
        if(!host || Find(t.Id)!=null || Refusal(t)!=null)throw new InvalidOperationException("Refused reservation");
        Write(Image with {History=Image.History.Append(new HostTransfer(t,Guid.Empty,null,Guid.Empty)).ToArray()});
    }
    internal void Replay(Guid id,Guid process)
    {
        var r=Active;
        if(!host || r?.Request.Id!=id || r.Request.Deposit || r.Save!=null || r.Replay!=Guid.Empty || process==Guid.Empty || process==r.Request.Intent.Writer)
            throw new InvalidOperationException("Invalid replay authorization");
        Change(r with {Replay=process});
    }
    internal void Seal(Guid id,Guid writer,BagSave save)
    {
        var r=Active;
        if(!host || r?.Request.Id!=id || writer!=(r.Replay==Guid.Empty?r.Request.Intent.Writer:r.Replay) || r.Save!=null || !r.Request.Accepts(save))
            throw new InvalidOperationException("Invalid native save certificate");
        Change(r with {Save=save});
    }
    internal void Commit(Guid id,BagSave save,Guid fresh)
    {
        var r=Active;
        if(!host || r?.Request.Id!=id || r.Save==null || r.Save!=save || fresh==Guid.Empty || fresh==r.Replay || fresh==r.Request.Intent.Writer)
            throw new InvalidOperationException("Invalid fresh load certificate");
        Change(r with {VerifiedBy=fresh});
    }
    private void Change(HostTransfer r)
    {
        var rows=(HostTransfer[])Image.History.Clone();
        rows[^1]=r;
        Write(Image with {History=rows});
    }
    public void Dispose(){lease?.Dispose();CryptographicOperations.ZeroMemory(key);}
}
