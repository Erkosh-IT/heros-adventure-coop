using HerosAdventureCoop.Stash;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

// Synthetic stash data on ephemeral loopback endpoints; no game assemblies or profiles.
var campaign=Guid.NewGuid();
var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
var key=StashWire.Key(token,campaign);
var client=Guid.NewGuid();
var session=Guid.NewGuid();
var declared=new StashSnapshot(campaign,8,new[]{new StashItem(23204,17),new StashItem(27103,4)});
var bytes=StashWire.Encode(campaign,key,new(StashMessage.State,client,session,9,declared));
void Check(bool test,string name)
{
    if(!test)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
bool Decodes(byte[] data)=>StashWire.Decode(data,false,campaign,key,out _);
void RejectMutation(string name,Action<byte[]> edit)
{
    var mutated=bytes.ToArray();
    edit(mutated);
    HMACSHA256.HashData(key,mutated.AsSpan(0,mutated.Length-32)).CopyTo(mutated,mutated.Length-32);
    Check(!Decodes(mutated),name);
}
void Await(Func<bool> done,string name,int timeout=10000)
{
    if(!SpinWait.SpinUntil(done,timeout))throw new TimeoutException(name);
    Console.WriteLine("PASS "+name);
}
Check(StashWire.Decode(bytes,false,campaign,key,out var decoded) && decoded.Snapshot.Items.SequenceEqual(declared.Items) &&
      decoded.Snapshot.Revision==declared.Revision,"full nonempty snapshot round trips");
Check(!StashWire.Decode(bytes,true,campaign,key,out _),"Host rejects State");
Check(!StashWire.Decode(bytes,false,Guid.NewGuid(),key,out _),"other campaign rejected");
Check(!StashWire.Decode(bytes,false,campaign,RandomNumberGenerator.GetBytes(32),out _),"wrong authentication key rejected");
Check(!Decodes(bytes[..^1]) && !Decodes(bytes.Concat(new byte[1]).ToArray()) && !Decodes(new byte[513]),"truncation, extension, oversized datagram rejected");
RejectMutation("unknown version rejected",b=>b[4]=2);
RejectMutation("unknown kind rejected",b=>b[5]=5);
RejectMutation("incorrect length rejected",b=>b[7]--);
RejectMutation("zero sender nonce rejected",b=>Array.Clear(b,24,16));
RejectMutation("zero session rejected",b=>Array.Clear(b,40,16));
RejectMutation("nonpositive sequence rejected",b=>Array.Clear(b,56,8));
RejectMutation("nonpositive revision rejected",b=>Array.Clear(b,64,8));
RejectMutation("impossible count rejected",b=>b[72]=3);
RejectMutation("unknown template rejected",b=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(73),7));
RejectMutation("repeated item rejected",b=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(81),23204));
RejectMutation("zero quantity rejected",b=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(77),0));
RejectMutation("excessive quantity rejected",b=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(77),1000000));
int Port(){using var probe=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;}
var port=Port();
var authoritative=new StashLink(true,"127.0.0.1",port,token,campaign,declared);
var join=new StashLink(false,"127.0.0.1",port,token,campaign);
try
{
    Await(()=>join.View.Connected && join.View.Snapshot.Items.SequenceEqual(declared.Items) &&
        authoritative.View.Session==join.View.Session,"two independent sockets obtain the full authoritative revision");
    var previous=join.View.Session;
    join.Dispose();
    join=new StashLink(false,"127.0.0.1",port,token,campaign);
    Await(()=>join.View.Connected && join.View.Session!=previous && join.View.Snapshot.Revision==8,"Join restart downloads current full state in a fresh session");
    previous=join.View.Session;
    authoritative.Dispose();
    Await(()=>!join.View.Connected && join.View.Snapshot==null,"Host loss invalidates remote view");
    var advanced=new StashSnapshot(campaign,9,new[]{new StashItem(23204,2)});
    authoritative=new StashLink(true,"127.0.0.1",port,token,campaign,advanced);
    Await(()=>join.View.Connected && join.View.Session!=previous && join.View.Snapshot.Items.SequenceEqual(advanced.Items),"Host restart supplies changed synthetic revision");
}
finally{join.Dispose();authoritative.Dispose();}

// A controlled Host endpoint emits authenticated invalid histories. It is a protocol fixture.
using var server=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
server.Client.ReceiveTimeout=5000;
using var player=new StashLink(false,"127.0.0.1",((IPEndPoint)server.Client.LocalEndPoint!).Port,token,campaign);
var sender=new IPEndPoint(IPAddress.Any,0);
StashFrame Receive(StashMessage kind)
{
    var end=DateTime.UtcNow.AddSeconds(6);
    do{
        var data=server.Receive(ref sender);
        if(StashWire.Decode(data,true,campaign,key,out var value) && value.Kind==kind)return value;
    }while(DateTime.UtcNow<end);
    throw new TimeoutException("Expected "+kind);
}
void Send(StashFrame frame){var packet=StashWire.Encode(campaign,key,frame);server.Send(packet,packet.Length,sender);}
var greeting=Receive(StashMessage.Hello);
Send(new(StashMessage.Challenge,greeting.Client,session,1));
var poll=Receive(StashMessage.Read);
Check(poll.Session==session && poll.Client==greeting.Client,"peer proves live challenge");
Send(new(StashMessage.State,greeting.Client,session,2,declared));
Await(()=>player.View.Connected,"authenticated initial snapshot");
void Rejected(StashFrame frame,string description)
{
    var before=player.View;
    Send(frame);
    Await(()=>player.View.Rejected>before.Rejected && player.View.Snapshot.Revision==before.Snapshot.Revision &&
        player.View.Snapshot.Items.SequenceEqual(before.Snapshot.Items),description);
}
Rejected(new(StashMessage.State,greeting.Client,session,2,declared),"duplicate snapshot refused");
Rejected(new(StashMessage.State,greeting.Client,Guid.NewGuid(),3,declared),"wrong session on actual bound Host socket refused");
Rejected(new(StashMessage.State,Guid.NewGuid(),session,3,declared),"wrong client incarnation refused");
Rejected(new(StashMessage.State,greeting.Client,session,3,new StashSnapshot(campaign,7,Array.Empty<StashItem>())),"older signed revision refused");
Rejected(new(StashMessage.State,greeting.Client,session,4,new StashSnapshot(campaign,8,Array.Empty<StashItem>())),"same revision with conflicting content refused");
using var forgedHost=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
var forged=StashWire.Encode(campaign,key,new(StashMessage.State,greeting.Client,session,8,new StashSnapshot(campaign,99,Array.Empty<StashItem>())));
forgedHost.Send(forged,forged.Length,sender);
Thread.Sleep(100);
Check(player.View.Snapshot.Revision==8,"wrong endpoint cannot replace client view");
Await(()=>!player.View.Connected && player.View.Snapshot==null,"silent peer expires before a new challenge");
var renewed=Receive(StashMessage.Hello);
var newSession=Guid.NewGuid();
Send(new(StashMessage.Challenge,renewed.Client,newSession,1));
var renewedPoll=Receive(StashMessage.Read);
Check(renewedPoll.Session==newSession && renewed.Client!=greeting.Client,"renewal rotates the Join nonce and Host challenge");
var previousRejects=player.View.Rejected;
Send(new(StashMessage.State,renewed.Client,newSession,2,new StashSnapshot(campaign,7,Array.Empty<StashItem>())));
Await(()=>player.View.Rejected>previousRejects && !player.View.Connected && player.View.Snapshot==null,"fresh authenticated session refuses persisted in-process revision rollback");
Send(new(StashMessage.State,renewed.Client,newSession,3,declared));
Await(()=>player.View.Connected && player.View.Session==newSession,"full matching state restores the view");
Rejected(new(StashMessage.State,greeting.Client,session,2,declared),"genuine previous-session State replay after reconnect refused");

int hostPort=Port();
using var host2=new StashLink(true,"127.0.0.1",hostPort,token,campaign,declared);
using var rawJoin=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
rawJoin.Client.ReceiveTimeout=5000;
rawJoin.Connect(IPAddress.Loopback,hostPort);
byte[] Request(StashFrame frame)
{
    var data=StashWire.Encode(campaign,key,frame);
    rawJoin.Send(data,data.Length);
    return data;
}
Guid Establish(Guid incarnation,out byte[] read)
{
    Request(new(StashMessage.Hello,incarnation,Guid.Empty,1));
    var replyEndpoint=new IPEndPoint(IPAddress.Any,0);
    var challenge=rawJoin.Receive(ref replyEndpoint);
    if(!StashWire.Decode(challenge,false,campaign,key,out var answer) || answer.Kind!=StashMessage.Challenge)throw new Exception("Host challenge missing");
    read=Request(new(StashMessage.Read,incarnation,answer.Session,2));
    var state=rawJoin.Receive(ref replyEndpoint);
    if(!StashWire.Decode(state,false,campaign,key,out var synced) || synced.Snapshot.Revision!=declared.Revision)throw new Exception("Host snapshot missing");
    return answer.Session;
}
var oldHostSession=Establish(Guid.NewGuid(),out var oldRead);
Await(()=>!host2.View.Connected,"Host lease expires at the original endpoint");
var newHostSession=Establish(Guid.NewGuid(),out _);
Check(newHostSession!=oldHostSession,"same bound Join endpoint receives a fresh Host lease");
var beforeReplay=host2.View.Rejected;
rawJoin.Send(oldRead,oldRead.Length);
Await(()=>host2.View.Rejected>beforeReplay && host2.View.Connected && host2.View.Session==newHostSession,"genuine previous-session Read replay from same endpoint refused");
Console.WriteLine("All stash wire and loopback checks passed (synthetic data only).");

