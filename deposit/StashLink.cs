using System;
using System.Buffers.Binary;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HerosAdventureCoop.Net;

namespace HerosAdventureCoop.Stash;

internal sealed record StashView(bool Connected, StashSnapshot Snapshot, Guid Session, string Fault, long Rejected);
internal enum StashMessage : byte { Hello=1, Challenge=2, Read=3, State=4 }
internal sealed record StashFrame(StashMessage Kind, Guid Client, Guid Session, long Sequence, StashSnapshot Snapshot=null);

internal static class StashWire
{
    internal const int Limit=512;
    private const int Header=64, Tag=32;

    internal static byte[] Key(string token, Guid campaign)
    {
        if (!UdpWire.ValidToken(token) || campaign==Guid.Empty)
            throw new ArgumentException("A paired campaign ID and 32-hex token are required");
        using var derive=new HMACSHA256(Convert.FromHexString(token));
        return derive.ComputeHash(Encoding.ASCII.GetBytes("HAST/stash/1/"+campaign.ToString("N")));
    }

    internal static byte[] Encode(Guid campaign, byte[] key, StashFrame msg)
    {
        int payload=msg.Kind==StashMessage.State ? 9+8*msg.Snapshot.Items.Count : 0;
        var bytes=new byte[Header+payload+Tag];
        var span=bytes.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(span,0x48415354); // HAST
        span[4]=1;
        span[5]=(byte)msg.Kind;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(6),(ushort)payload);
        campaign.TryWriteBytes(span.Slice(8,16));
        msg.Client.TryWriteBytes(span.Slice(24,16));
        msg.Session.TryWriteBytes(span.Slice(40,16));
        BinaryPrimitives.WriteInt64BigEndian(span.Slice(56),msg.Sequence);
        if (payload!=0)
        {
            BinaryPrimitives.WriteInt64BigEndian(span.Slice(Header),msg.Snapshot.Revision);
            span[Header+8]=(byte)msg.Snapshot.Items.Count;
            int offset=Header+9;
            foreach(var row in msg.Snapshot.Items)
            {
                BinaryPrimitives.WriteInt32BigEndian(span.Slice(offset),row.ItemId);
                BinaryPrimitives.WriteInt32BigEndian(span.Slice(offset+4),row.Quantity);
                offset+=8;
            }
        }
        using var mac=new HMACSHA256(key);
        mac.ComputeHash(bytes,0,bytes.Length-Tag).CopyTo(bytes,bytes.Length-Tag);
        return bytes;
    }

    internal static bool Decode(byte[] bytes, bool receiverIsHost, Guid campaign, byte[] key, out StashFrame msg)
    {
        msg=null;
        if(bytes.Length<Header+Tag || bytes.Length>Limit)return false;
        var span=bytes.AsSpan();
        if(BinaryPrimitives.ReadUInt32BigEndian(span)!=0x48415354 || span[4]!=1 ||
           new Guid(span.Slice(8,16))!=campaign)return false;
        var kind=(StashMessage)span[5];
        if(receiverIsHost ? kind is not (StashMessage.Hello or StashMessage.Read)
            : kind is not (StashMessage.Challenge or StashMessage.State))return false;
        int n=BinaryPrimitives.ReadUInt16BigEndian(span.Slice(6));
        if(n!=bytes.Length-Header-Tag || (kind==StashMessage.State ? n<9 || n>25 : n!=0))return false;
        using var mac=new HMACSHA256(key);
        if(!CryptographicOperations.FixedTimeEquals(mac.ComputeHash(bytes,0,Header+n),span.Slice(Header+n)))return false;
        var client=new Guid(span.Slice(24,16));
        var session=new Guid(span.Slice(40,16));
        long seq=BinaryPrimitives.ReadInt64BigEndian(span.Slice(56));
        if(client==Guid.Empty || (session==Guid.Empty)!=(kind==StashMessage.Hello) || seq<1)return false;
        StashSnapshot state=null;
        if(kind==StashMessage.State)
        {
            long revision=BinaryPrimitives.ReadInt64BigEndian(span.Slice(Header));
            int count=span[Header+8];
            if(revision<1 || count>2 || n!=9+8*count)return false;
            var items=new StashItem[count];
            int previous=0;
            for(int i=0;i<count;i++)
            {
                int offset=Header+9+i*8;
                int id=BinaryPrimitives.ReadInt32BigEndian(span.Slice(offset));
                int qty=BinaryPrimitives.ReadInt32BigEndian(span.Slice(offset+4));
                if(id is not (23204 or 27103) || id<=previous || qty is <1 or >999999)return false;
                previous=id;
                items[i]=new StashItem(id,qty);
            }
            state=new StashSnapshot(campaign,revision,items);
        }
        msg=new StashFrame(kind,client,session,seq,state);
        return true;
    }
}

// The socket worker only reads immutable Host state. The client retains a revision
// high-water mark across link loss; the public view hides it until a fresh challenge succeeds.
internal sealed class StashLink : IDisposable
{
    private const int IntervalMs=400, LeaseMs=3200;
    private readonly bool host;
    private readonly Guid campaign;
    private readonly byte[] key;
    private readonly UdpClient socket;
    private readonly Thread worker;
    private readonly IPEndPoint address;
    private volatile StashSnapshot authoritative;
    private volatile StashView view;
    private volatile bool stopping;
    private IPEndPoint peer;
    private Guid client,session;
    private long sent,received,heard,nextSend,rejected;
    private StashSnapshot lastVerified;
    internal StashView View => view;

    // Only the Host's main-thread adapter supplies snapshots re-read from its ledger.
    internal void Publish(StashSnapshot committed)
    {
        if (!host || committed == null || committed.CampaignId != campaign)
            throw new InvalidOperationException("Wrong stash authority");
        var previous = authoritative;
        if (ReferenceEquals(previous, committed)) return;
        if (committed.Revision == previous.Revision && committed.Items.SequenceEqual(previous.Items)) return;
        if (committed.Revision != checked(previous.Revision + 1))
            throw new InvalidOperationException("Unexpected stash revision");
        authoritative = committed;
    }

    internal StashLink(bool host,string ipv4,int port,string token,Guid campaignId,StashSnapshot hostSnapshot=null)
    {
        if(!IPAddress.TryParse(ipv4,out var ip) || ip.AddressFamily!=AddressFamily.InterNetwork ||
           ip.Equals(IPAddress.Any) || ip.GetAddressBytes()[0]>=224 || port is <1 or >65535 ||
           host!=(hostSnapshot!=null) || (host && hostSnapshot.CampaignId!=campaignId))
            throw new ArgumentException("Invalid stash endpoint or authority");
        this.host=host;
        campaign=campaignId;
        authoritative=hostSnapshot;
        key=StashWire.Key(token,campaign);
        address=new IPEndPoint(ip,port);
        socket=new UdpClient(AddressFamily.InterNetwork);
        try
        {
            if(host){socket.ExclusiveAddressUse=true;socket.Client.Bind(address);}
            else socket.Connect(address);
            socket.Client.ReceiveTimeout=80;
            Reset();
            worker=new Thread(Run){IsBackground=true,Name="Hero team stash"};
            worker.Start();
        }
        catch {socket.Dispose();throw;}
    }

    private void Reset()
    {
        peer=null;
        client=host?Guid.Empty:Guid.NewGuid();
        session=Guid.Empty;
        sent=received=heard=nextSend=0;
        view=new StashView(false,authoritative,Guid.Empty,null,rejected);
    }
    private void Send(StashMessage kind,long now)
    {
        var packet=StashWire.Encode(campaign,key,new StashFrame(kind,client,session,checked(++sent),
            kind==StashMessage.State?authoritative:null));
        if(host)socket.Send(packet,packet.Length,peer);
        else socket.Send(packet,packet.Length);
        nextSend=now+IntervalMs;
    }
    private void MarkConnected(StashSnapshot snapshot)
    {
        view=new StashView(true,snapshot,session,null,rejected);
    }
    private void Reject()
    {
        if(rejected<long.MaxValue)rejected++;
        view=view with {Rejected=rejected};
    }

    private bool Handle(StashFrame frame,IPEndPoint sender,long now)
    {
        if(host)
        {
            if(peer!=null && (!peer.Equals(sender) || frame.Client!=client))return false;
            if(frame.Kind==StashMessage.Hello)
            {
                if(view.Connected || frame.Sequence<=received)return false;
                if(peer==null){peer=sender;client=frame.Client;session=Guid.NewGuid();heard=now;}
                received=frame.Sequence;
                if(now>=nextSend)Send(StashMessage.Challenge,now);
                return true;
            }
            if(peer==null || frame.Session!=session || frame.Sequence<=received)return false;
            received=frame.Sequence;
            heard=now;
            // The first valid Read echoes our random challenge. Later reads renew the lease.
            if(!view.Connected || now>=nextSend)Send(StashMessage.State,now);
            MarkConnected(authoritative);
            return true;
        }
        if(!sender.Equals(address) || frame.Client!=client || frame.Sequence<=received)return false;
        if(frame.Kind==StashMessage.Challenge)
        {
            if(session!=Guid.Empty)return false;
            session=frame.Session;
            received=frame.Sequence;heard=now;nextSend=0;
            return true;
        }
        if(session==Guid.Empty || frame.Session!=session)return false;
        var snapshot=frame.Snapshot;
        if(lastVerified!=null && (snapshot.Revision<lastVerified.Revision ||
            (snapshot.Revision==lastVerified.Revision && !snapshot.Items.SequenceEqual(lastVerified.Items))))return false;
        received=frame.Sequence;heard=now;lastVerified=snapshot;
        MarkConnected(snapshot);
        return true;
    }

    private void Run()
    {
        try
        {
            while(!stopping)
            {
                long now=Environment.TickCount64;
                if(session!=Guid.Empty && now-heard>=LeaseMs)Reset();
                try
                {
                    if(!host && now>=nextSend)Send(session==Guid.Empty?StashMessage.Hello:StashMessage.Read,now);
                    var sender=new IPEndPoint(IPAddress.Any,0);
                    var data=socket.Receive(ref sender);
                    now=Environment.TickCount64;
                    if(session!=Guid.Empty && now-heard>=LeaseMs)Reset();
                    if(!StashWire.Decode(data,host,campaign,key,out var frame) || !Handle(frame,sender,now))Reject();
                }
                catch(SocketException e) when(UdpWire.Transient(e.SocketErrorCode)){ }
            }
        }
        catch(Exception e) when(!stopping)
        {
            view=new StashView(false,authoritative,Guid.Empty,e.GetType().Name,rejected);
        }
        catch(Exception) when(stopping){ }
    }
    public void Dispose()
    {
        stopping=true;socket.Dispose();worker.Join();CryptographicOperations.ZeroMemory(key);
        Reset();
    }
}
