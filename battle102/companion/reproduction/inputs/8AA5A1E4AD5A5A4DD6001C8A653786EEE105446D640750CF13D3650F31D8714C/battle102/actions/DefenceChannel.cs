using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HerosAdventureCoop.Stash;

namespace HerosAdventureCoop.Battle;

internal static class BoundTurnSample
{
    // A published sample is allowed to lag the native main-thread turn. In particular
    // ActorInAction legitimately becomes null between fighters. It cannot authorize input.
    internal static bool Matches(string json, int map, int unit, int template, int team, int x, int y, int hp, int ep)
    {
        if (string.IsNullOrEmpty(json) || json.Length>1050) return false;
        static bool Number(JsonElement e,int n) => e.ValueKind==JsonValueKind.Number && e.TryGetInt32(out int v) && v==n;
        try
        {
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("v",out var version) || !Number(version,1) ||
                !root.TryGetProperty("turn",out var turn) || !Number(turn,unit) ||
                !root.TryGetProperty("map",out var mapId) || !Number(mapId,map) ||
                !root.TryGetProperty("outcome",out var outcome) || outcome.ValueKind!=JsonValueKind.Null ||
                !root.TryGetProperty("actors",out var actors) || actors.ValueKind!=JsonValueKind.Array || actors.GetArrayLength()!=3)
                return false;
            int matches=0;
            foreach(var row in actors.EnumerateArray())
            {
                if(row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=16) return false;
                foreach(var value in row.EnumerateArray())
                    if(value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out _)) return false;
                if(!Number(row[0],unit)) continue;
                if(++matches!=1 || !Number(row[1],template) || !Number(row[2],team) || !Number(row[3],0) ||
                    !Number(row[4],x) || !Number(row[5],y) || !Number(row[6],hp) || !Number(row[8],ep) || !Number(row[15],1))
                    return false;
            }
            return matches==1;
        }
        catch(JsonException){return false;}
    }
}

// Handles identify distinct live battle actors, independent of persistent character/template IDs.
// The native adapter must independently verify provenance, owner and temporary allied membership.
internal readonly record struct DefenceBinding(int HostUnit, int Unit, long Activation, string NativeDigest,
    bool TemporaryAlliedActor, bool RecipientBound, string Choices)
{
    internal bool Valid => TemporaryAlliedActor && RecipientBound && HostUnit>0 && Unit>0 && HostUnit!=Unit &&
        Activation>0 && NativeDigest?.Length==64 && Array.TrueForAll(NativeDigest.ToCharArray(), c => c is >= '0' and <= '9' or >= 'A' and <= 'F') &&
        BattleChoices.ValidSet(Choices);
}

internal static class BattleChoices
{
    internal static bool Contains(string choices,string value) => choices!=null && Valid(value) && Array.IndexOf(choices.Split(','),value)>=0;
    internal static bool ValidSet(string choices)
    {
        if(string.IsNullOrEmpty(choices) || choices.Length>750)return false;
        var items=choices.Split(',');
        return items.Length<=64 && items.All(Valid) && items.Distinct(StringComparer.Ordinal).Count()==items.Length;
    }
    internal static bool Valid(string value)
    {
        if(value=="wait")return true;
        if(string.IsNullOrEmpty(value) || value.Length>30)return false;
        var f=value.Split(':');
        static bool Num(string s,out int v) => int.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out v) &&
            s==v.ToString(CultureInfo.InvariantCulture);
        return (f.Length is 2 or 3 && f[0]=="attack" && Num(f[1],out int id) && id>0 &&
            (f.Length==2 || Num(f[2],out int skill) && skill>0)) ||
            (f.Length==3 && f[0]=="move" && Num(f[1],out int x) && Math.Abs((long)x)<=512 && Num(f[2],out int y) && Math.Abs((long)y)<=512);
    }
}

internal enum DefenceState { Inactive, Offered, Requested, Applying, Confirmed, Held }

// Host retains the committed result until the original Join acknowledges it.
// A disconnected battle is held, even when the connection comes back.
internal sealed class DefenceChannel : IDisposable
{
    private readonly WithdrawalWire wire;
    private readonly bool host;
    private readonly Guid scope;
    private bool connected, acknowledged;
    private DefenceBinding? binding;
    internal DefenceState State { get; private set; }
    internal Guid Encounter { get; private set; }
    internal long Revision { get; private set; }
    internal string Ticket { get; private set; }
    internal string Choice { get; private set; }
    internal string Options { get; private set; }
    internal string LastConfirmed { get; private set; }
    internal string LastConfirmedTicket { get; private set; }
    internal string DonorProof { get; private set; }
    private bool donorChanged;

    internal DefenceChannel(bool host,string ipv4,int port,string token)
    {
        this.host=host;
        using var mac=new HMACSHA256(Convert.FromHexString(token));
        var secret=mac.ComputeHash(Encoding.ASCII.GetBytes("Hero/native-battle-choice/0.10.2"));
        try{
            scope=new Guid(secret.AsSpan(16,16));
            wire=new WithdrawalWire(host,ipv4,port,Convert.ToHexString(secret.AsSpan(0,16)),scope);
        }finally{CryptographicOperations.ZeroMemory(secret);}
    }
    private void Reset(Guid id)
    {
        Encounter=id; Revision=0; binding=null; Ticket=Choice=Options=LastConfirmed=LastConfirmedTicket=null;
        DonorProof=null; donorChanged=false;
        acknowledged=false; State=DefenceState.Inactive; wire.Clear();
    }
    private bool Connect()
    {
        wire.Tick(scope);
        if(connected && !wire.Ready){
            wire.Clear();
            DonorProof=null;
            if(host && Encounter!=Guid.Empty)State=DefenceState.Held;
            else Reset(Guid.Empty);
        }
        return connected=wire.Ready;
    }

    internal void HostTick(Guid id,DefenceBinding? proof,Func<DefenceBinding,string,bool> legal,
        Action<DefenceBinding,string> dispatch,Func<DefenceBinding,string,bool> confirmed)
    {
        if(!host)throw new InvalidOperationException("Requires Host");
        if(id!=Encounter)Reset(id);
        if(!Connect() || id==Guid.Empty)return;
        var message=wire.TryRead(out var m) && m.Receipt==Encounter && m.Verb==WithdrawalVerb.Request ? m.Payload : null;
        if(message=="donor-conflict"){State=DefenceState.Held;Publish();return;}
        if(message?.StartsWith("donor;",StringComparison.Ordinal)==true && State!=DefenceState.Held){
            var body=message.Substring(6);
            if(!ValidDonor(body) || DonorProof!=null && DonorProof!=body){State=DefenceState.Held;Publish();return;}
            DonorProof=body;
        }
        if(State==DefenceState.Applying){
            try{
                if(confirmed(binding.Value,Choice)){
                    LastConfirmed=Choice; LastConfirmedTicket=Ticket; State=DefenceState.Confirmed;
                }
            }catch{State=DefenceState.Held;Publish();throw;}
        }
        if(State==DefenceState.Confirmed){
            if(message=="seen;"+Ticket)acknowledged=true;
            // Reopen only on another control activation, or another legal decision after a completed move.
            if(!acknowledged || proof?.Valid!=true || proof==binding ||
                (proof.Value.Activation<=binding.Value.Activation &&
                 !(Choice.StartsWith("move:",StringComparison.Ordinal) && proof.Value.Activation==binding.Value.Activation))){
                Publish();return;
            }
        }
        if(State==DefenceState.Applying || State==DefenceState.Held){Publish();return;}
        if(proof?.Valid!=true){
            if(State==DefenceState.Offered) Revision=checked(Revision+1);
            State=DefenceState.Inactive;binding=null;Ticket=Choice=Options=null;Publish();return;
        }
        if(proof!=binding || State==DefenceState.Confirmed){
            binding=proof; Revision=checked(Revision+1); acknowledged=false; Choice=null;
            var p=proof.Value;
            Ticket=FormattableString.Invariant($"{Guid.NewGuid():N}|{Revision}|{p.Unit}|{p.Activation}|{p.NativeDigest}");
            Options=p.Choices;State=DefenceState.Offered;
        }
        if(message!=null){
            var parts=message.Split(';');
            if(parts.Length==3 && parts[0]=="choose" && parts[1]==Ticket && BattleChoices.Contains(Options,parts[2])){
                Choice=parts[2]; State=DefenceState.Held;
                try{
                    if(legal(binding.Value,Choice)){
                        State=DefenceState.Applying; dispatch(binding.Value,Choice);
                    }
                }catch{State=DefenceState.Held;Publish();throw;}
            }
        }
        Publish();
    }
    private void Publish()
    {
        switch(State){
            case DefenceState.Inactive: wire.Set(WithdrawalVerb.Hold,Encounter,"unbound;"+Revision.ToString(CultureInfo.InvariantCulture));break;
            case DefenceState.Offered: wire.Set(WithdrawalVerb.Permit,Encounter,"offer;"+Ticket+";"+Options);break;
            case DefenceState.Applying: wire.Set(WithdrawalVerb.Permit,Encounter,"applying;"+Ticket+";"+Choice);break;
            case DefenceState.Confirmed: wire.Set(WithdrawalVerb.Final,Encounter,"confirmed;"+Ticket+";"+Choice);break;
            case DefenceState.Held: wire.Set(WithdrawalVerb.Hold,Encounter,"held");break;
        }
    }
    private static bool ValidDonor(string body) => !string.IsNullOrEmpty(body) && body.Length<=1044 &&
        body.All(c=>c>=' ' && c<='~') && body.Count(c=>c==';')==2;

    internal void JoinTick(Guid accepted,string donor=null)
    {
        if(host)throw new InvalidOperationException("Requires Join");
        if(accepted!=Encounter)Reset(accepted);
        if(!Connect() || Encounter==Guid.Empty)return;
        if(donor!=null){
            if(!ValidDonor(donor) || DonorProof!=null && donor!=DonorProof)donorChanged=true;
            else DonorProof=donor;
        }
        if(donorChanged){
            State=DefenceState.Held;Options=null;wire.Set(WithdrawalVerb.Request,Encounter,"donor-conflict");return;
        }
        if(State==DefenceState.Inactive && DonorProof!=null)wire.Set(WithdrawalVerb.Request,Encounter,"donor;"+DonorProof);
        if(!wire.TryRead(out var m) || m.Receipt!=Encounter)return;
        var parts=m.Payload.Split(';');
        if(m.Verb==WithdrawalVerb.Hold){
            if(m.Payload=="held"){State=DefenceState.Held;Options=null;wire.Clear();}
            else if(State!=DefenceState.Held && parts.Length==2 && parts[0]=="unbound" &&
                long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var watermark) && watermark>=Revision){
                State=DefenceState.Inactive; Revision=watermark; Ticket=Choice=Options=null;
                if(DonorProof==null)wire.Clear();else wire.Set(WithdrawalVerb.Request,Encounter,"donor;"+DonorProof);
            }
            return;
        }
        if(State==DefenceState.Held || parts.Length!=3)return;
        if(m.Verb==WithdrawalVerb.Permit && parts[0]=="offer" && TryTicket(parts[1],out long rev) && rev>Revision &&
            BattleChoices.ValidSet(parts[2])){
            State=DefenceState.Offered; Revision=rev; Ticket=parts[1]; Options=parts[2]; Choice=null;wire.Clear();return;
        }
        if(Ticket!=parts[1] || Choice!=parts[2] || State is not (DefenceState.Requested or DefenceState.Applying or DefenceState.Confirmed))return;
        if(m.Verb==WithdrawalVerb.Permit && parts[0]=="applying" && State!=DefenceState.Confirmed)State=DefenceState.Applying;
        if(m.Verb==WithdrawalVerb.Final && parts[0]=="confirmed"){
            State=DefenceState.Confirmed; LastConfirmed=Choice;LastConfirmedTicket=Ticket;
            wire.Set(WithdrawalVerb.Request,Encounter,"seen;"+Ticket);
        }
    }
    private static bool TryTicket(string value,out long rev)
    {
        rev=0;
        var f=value.Split('|');
        return f.Length==5 && Guid.TryParseExact(f[0],"N",out var n) && n!=Guid.Empty &&
            long.TryParse(f[1],NumberStyles.None,CultureInfo.InvariantCulture,out rev) && rev>0 &&
            int.TryParse(f[2],NumberStyles.None,CultureInfo.InvariantCulture,out int unit) && unit>0 &&
            long.TryParse(f[3],NumberStyles.None,CultureInfo.InvariantCulture,out long turn) && turn>0 &&
            f[4].Length==64 && Array.TrueForAll(f[4].ToCharArray(),c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    }
    internal bool Request(Guid id,string ticket,string choice)
    {
        if(host || !connected || id!=Encounter || id==Guid.Empty || State!=DefenceState.Offered ||
            ticket!=Ticket || !BattleChoices.Contains(Options,choice))return false;
        Choice=choice; State=DefenceState.Requested;
        wire.Set(WithdrawalVerb.Request,id,"choose;"+ticket+";"+choice);return true;
    }
    internal void TickHold()
    {
        if(host && Connect() && Encounter!=Guid.Empty){State=DefenceState.Held;Publish();}
    }
    internal void Freeze()
    {
        if(host && Encounter!=Guid.Empty){State=DefenceState.Held;if(connected)Publish();}
    }
    public void Dispose()=>wire.Dispose();
}
