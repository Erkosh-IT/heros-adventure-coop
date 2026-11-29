using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using BepInEx;
using UnityEngine;
using UnityEngine.UI;

namespace HerosAdventureCoop.QA;

// Installed only in the disposable QA game copies. Host uses the same owned native choices as the player.
// Join searches the rendered panel and clicks its buttons, including the ordinary next-choice control.
internal static class VictoryDriver
{
    const string StarterLabel="Skill 40201";
    static bool armed, host, activeHostTurn, hostMoved, hostSpent, joinMoved, targetHurtBeforeJoin;
    static int number, hostActivation;
    static long next, started, currentActivation;
    static string mode, identity, lastTicket, error, lastTraceStatus;
    static Type pilot, runtime, probe;
    static readonly List<string> receipts=new();
    internal static object Evidence()
    {
        string details=null;
        if(armed && host){try{details=(string)Public("NativeChoicesEvidence");}catch(Exception e){details=e.GetBaseException().Message;}}
        return new {Armed=armed,Mode=mode,Encounter=identity,Error=error,Events=number,Receipts=receipts.ToArray(),NativeChoices=details,Route=NativeRoute.Read()};
    }
    static object Public(string name,params object[] args)=>pilot.GetMethod(name,BindingFlags.Public|BindingFlags.Static).Invoke(null,args);
    static string Field(Type t,string name)=>t.GetProperty(name,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static)?.GetValue(null)?.ToString();
    static string State()=>host?Field(probe,"Latest"):Field(runtime,"RemoteState");
    internal static void Arm(bool isHost,string request)
    {
        if(armed || Environment.UserName!="Hero"+(isHost?"Host":"Join") || request is not ("gueststrike" or "hoststrike" or "bothstrike"))
            throw new InvalidOperationException("Unexpected QA role or duplicate arm");
        host=isHost;
        pilot=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.BattlePilot").GetType("HerosAdventureCoop.TrainingBattlePilot",true);
        runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="HerosAdventureCoop.Diagnostics").GetType("HerosAdventureCoop.BattleRuntime",true);
        probe=runtime.Assembly.GetType("HerosAdventureCoop.BattleProbe",true);
        using var evidence=JsonDocument.Parse((string)Public("Evidence"));
        identity=evidence.RootElement.GetProperty("Encounter").GetString();
        if(!Guid.TryParse(identity,out var id) || id==Guid.Empty || !(bool)pilot.GetProperty("Enabled").GetValue(null))
            throw new InvalidOperationException("A verified, bound fight is required");
        using var snapshot=JsonDocument.Parse(State());
        if(snapshot.RootElement.GetProperty("actors").GetArrayLength()!=3)throw new InvalidOperationException("Three native participants required");
        mode=request;armed=true;started=Environment.TickCount64;
        Record("armed",null);
    }
    static void Record(string kind,string choice)
    {
        if(number>=72){armed=false;error="QA evidence limit";return;}
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HeroCoopQA99");
        var stem=Path.Combine(folder,"battle101-"+mode+"-"+Environment.ProcessId+"-"+(++number).ToString("D2"));
        File.WriteAllText(stem+".json",JsonSerializer.Serialize(new {PID=Environment.ProcessId,Role=host?"Host":"Join",Mode=mode,Encounter=identity,
            UTC=DateTime.UtcNow,Frame=Time.frameCount,Stage=kind,Choice=choice,Error=error,Native=State(),Gate=(string)Public("Evidence"),Panel=PanelProbe.Read()}));
        if(kind=="armed" || kind=="action" || kind=="result")ScreenCapture.CaptureScreenshot(stem+".png",1);
    }
    internal static void Tick()
    {
        if(!armed || Environment.TickCount64<next)return;
        next=Environment.TickCount64+250;
        try{Run();}catch(Exception e){error=e.GetBaseException().Message;armed=false;Record("error",null);}
    }
    static void Run()
    {
        if(Environment.TickCount64-started>600000)throw new InvalidOperationException("Timed out waiting for the native battle");
        string current=State();
        if(string.IsNullOrEmpty(current)){
            if(!host && !string.IsNullOrEmpty(Field(runtime,"LastCompletedState"))){Record("result",null);armed=false;}
            return;
        }
        using var json=JsonDocument.Parse(current);var state=json.RootElement;
        if(state.GetProperty("outcome").ValueKind!=JsonValueKind.Null){Record("result",null);armed=false;return;}
        var turn=state.GetProperty("turn");
        if(turn.ValueKind!=JsonValueKind.Number || (host ? turn.GetInt32()!=100401 : turn.GetInt32()!=-1)){
            activeHostTurn=false;return;
        }
        if(state.GetProperty("control").GetInt32() is not (0 or 1))return;
        var rows=state.GetProperty("actors").EnumerateArray().ToArray();
        if(rows.Length!=3)return;
        var self=rows.Single(a=>a[0].GetInt32()==(host?100401:-1));
        var enemy=rows.FirstOrDefault(a=>a[2].GetInt32()==1 && a[15].GetInt32()==1);
        if(enemy.ValueKind==JsonValueKind.Undefined)return;
        var ally=rows.First(a=>a[0].GetInt32()==(host?-1:100401));
        var route=NativeRoute.Distances(identity,enemy[0].GetInt32(),enemy[4].GetInt32(),enemy[5].GetInt32(),(ally[4].GetInt32(),ally[5].GetInt32()));
        bool attack=mode=="bothstrike" || (host?mode=="hoststrike":mode=="gueststrike");
        int allyDistance=Math.Abs(ally[4].GetInt32()-enemy[4].GetInt32())+Math.Abs(ally[5].GetInt32()-enemy[5].GetInt32());
        bool parkForPartner=mode=="bothstrike" && !host && enemy[0].GetInt32()==20841 &&
            (enemy[6].GetInt32()==enemy[7].GetInt32() || allyDistance<3);
        bool alreadyHit=mode=="bothstrike" && receipts.Any(r=>r.Contains(" attack:",StringComparison.Ordinal));
        if(alreadyHit){
            using var evidence=JsonDocument.Parse((string)Public("Evidence"));
            // Host alone follows up once its journal proves the partner also removed enemy HP.
            attack=(!host && targetHurtBeforeJoin) || (host && evidence.RootElement.GetProperty("History").EnumerateArray().Any(a=>
                a.GetProperty("Actor").GetInt32()==-1 &&
                a.GetProperty("Target").GetInt32()==enemy[0].GetInt32() &&
                a.GetProperty("HPBefore").GetInt32()>a.GetProperty("HPAfter").GetInt32()));
        }
        if(host){
            if(!activeHostTurn){activeHostTurn=true;hostMoved=hostSpent=false;hostActivation++;}
            if(hostSpent)return;
            string available=(string)Public("HostChoices");
            var opts=string.IsNullOrEmpty(available)?null:JsonSerializer.Deserialize<string[]>(available);
            if(opts==null || opts.Length==0)return;
            bool leaveDoorOpen=alreadyHit && attack && enemy[0].GetInt32()==20841 && allyDistance<=1;
            var chosen=leaveDoorOpen ? (opts.Contains("wait")?"wait":null) : Pick(opts,self,enemy,attack,!hostMoved,route);
            if(chosen==null)return;
            Record("action",chosen);
            Public("HostChoose",chosen);
            receipts.Add(hostActivation+" "+chosen);
            if(chosen.StartsWith("move:",StringComparison.Ordinal)){hostMoved=true;next=Environment.TickCount64+1000;}
            else hostSpent=true;
            return;
        }
        using var record=JsonDocument.Parse((string)Public("Evidence"));var gate=record.RootElement;
        if(!Guid.TryParse(gate.GetProperty("Encounter").GetString(),out var id) || id!=Guid.Parse(identity))return;
        string status=gate.GetProperty("State").GetString();
        if(status=="Held")throw new InvalidOperationException("Host held the requested action: "+gate.ToString());
        if(status!="Offered"){if(status=="Confirmed"&&lastTraceStatus!=status)Record("confirmed",null);lastTraceStatus=status;return;}
        lastTraceStatus=status;
        string ticket=gate.GetProperty("Ticket").GetString();
        if(string.IsNullOrEmpty(ticket) || ticket==lastTicket)return;
        // Tickets rearm after a committed move even when the owning native activation stays current.
        string[] parts=ticket.Split('|');
        if(parts.Length<4 || !long.TryParse(parts[3],out long activation))throw new InvalidOperationException("Invalid action activation");
        if(activation!=currentActivation){joinMoved=false;currentActivation=activation;}
        var offered=gate.GetProperty("Options").EnumerateArray().Select(x=>x.GetString()).ToArray();
        var nextChoice=parkForPartner && !alreadyHit ? (offered.Contains("wait")?"wait":null) : Pick(offered,self,enemy,attack,!joinMoved,route);
        if(nextChoice==null)return;
        var root=GameObject.Find("CoopBattle101.Join");
        if(!root || !root.activeInHierarchy)return;
        var buttons=root.GetComponentsInChildren<Button>().Where(b=>b && b.gameObject.activeInHierarchy && b.isActiveAndEnabled && b.IsInteractable()).ToArray();
        string[] fields=nextChoice.Split(':');
        string name=fields[0] switch {"attack"=>"Attack","move"=>"Move","wait"=>"Wait",_=>throw new InvalidOperationException("Unknown gate offer")};
        var candidate=buttons.SingleOrDefault(b=>b.name=="CoopBattle101."+name);
        bool matches=candidate && (name!="Move" || candidate.GetComponentInChildren<Text>()?.text.Contains("("+fields[1]+", "+fields[2]+")")==true);
        if(matches && name=="Attack" && fields.Length==3)matches=candidate.GetComponentInChildren<Text>()?.text==((fields[2]=="40201" ? StarterLabel : "Luohan Fist")+" on Doctor"); if(!matches){var cycle=buttons.SingleOrDefault(b=>b.name=="CoopBattle101.Next");if(cycle)cycle.onClick.Invoke();return;}
        if(name=="Attack" && !alreadyHit)targetHurtBeforeJoin=enemy[6].GetInt32()<enemy[7].GetInt32();
        Record("action",nextChoice);lastTicket=ticket;
        candidate.onClick.Invoke();
        receipts.Add(ticket+" "+nextChoice);
        if(name=="Move")joinMoved=true;
    }
    static string Pick(string[] options,JsonElement own,JsonElement foe,bool canAttack,bool canMove,Dictionary<(int,int),int> route)
    {
        string hit="attack:"+foe[0].GetInt32().ToString(CultureInfo.InvariantCulture);
        if(!host)hit += receipts.Any(r=>r.EndsWith(":40201",StringComparison.Ordinal)) ? ":40202" : ":40201"; if(canAttack && options.Contains(hit))return hit;
        int x=own[4].GetInt32(), y=own[5].GetInt32(), tx=foe[4].GetInt32(),ty=foe[5].GetInt32();
        int current=Math.Abs(x-tx)+Math.Abs(y-ty);
        if(!canAttack && canMove && current<=1){
            var leave=options.Where(a=>a.StartsWith("move:",StringComparison.Ordinal)).Select(a=>{
                var f=a.Split(':');int distance=Math.Abs(int.Parse(f[1])-tx)+Math.Abs(int.Parse(f[2])-ty);
                return new {Key=a,Distance=distance};
            }).Where(a=>a.Distance>=2).OrderByDescending(a=>a.Distance).ThenBy(a=>a.Key,StringComparer.Ordinal).FirstOrDefault();
            if(leave!=null)return leave.Key;
        }
        if(route!=null && canMove && canAttack){
            int cost=route.TryGetValue((x,y),out var c)?c:int.MaxValue;
            var path=options.Where(a=>a.StartsWith("move:",StringComparison.Ordinal)).Select(a=>{
                var f=a.Split(':');var cell=(int.Parse(f[1]),int.Parse(f[2]));
                return new {Key=a,Cost=route.TryGetValue(cell,out var cost2)?cost2:int.MaxValue};
            }).Where(x=>x.Cost<cost).OrderBy(x=>x.Cost).ThenBy(x=>x.Key,StringComparer.Ordinal).FirstOrDefault();
            if(path!=null)return path.Key;
        }
        // Leave a free approach for the attacking partner; the helper never monopolizes the only adjacent tile.
        if(canMove && (canAttack || current>3)){
            var moves=options.Where(a=>a.StartsWith("move:",StringComparison.Ordinal)).Select(a=>{
                var f=a.Split(':');int px=int.Parse(f[1],CultureInfo.InvariantCulture),py=int.Parse(f[2],CultureInfo.InvariantCulture);
                return new {Key=a,X=px,Y=py,Distance=Math.Abs(px-tx)+Math.Abs(py-ty)};
            }).Where(a=>a.Distance<current && (canAttack || a.Distance>=3)).OrderBy(a=>a.Distance).ThenByDescending(a=>a.Y).ThenBy(a=>a.X);
            var move=moves.FirstOrDefault();if(move!=null)return move.Key;
        }
        return options.Contains("wait")?"wait":null;
    }
}



