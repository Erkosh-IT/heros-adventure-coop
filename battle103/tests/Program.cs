using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using HerosAdventureCoop;
using HerosAdventureCoop.Battle;

void Need(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
    Console.WriteLine("PASS " + label);
}
LearnedSkillTests.Run(Need);
LearnedSkillV103Tests.Run(Need);
CharacterSnapshotTests.Run(Need);
var view = new JoinBattleView { EnemyId = 20841, EnemyName = "Doctor" };
const string command = "attack:20841:40202";
Need(BattleChoices.Valid(command) && view.CommandLabel(command) == "Luohan Fist on Doctor", "signed skill and UI agree on the enemy and martial art");
Need(!BattleChoices.Valid("attack:20841:040202") && view.CommandLabel("attack:20842:40202") == null, "noncanonical skill ID and different UI target rejected");
int port;
using (var chooser = new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) port=((IPEndPoint)chooser.Client.LocalEndPoint!).Port;
var key=Guid.NewGuid().ToString("N");
using var host=new DefenceChannel(true,"127.0.0.1",port,key);
using var join=new DefenceChannel(false,"127.0.0.1",port,key);
var encounter=Guid.NewGuid();
const string first = "attack:20841:40201";
var donor="100401:"+new string('A',64)+";40201/1,40202/1;fixture";
DefenceBinding? turn=null;
int count=0;
void Until(Func<bool> ready,string label)
{
    var timer=Stopwatch.StartNew();
    while(!ready() && timer.ElapsedMilliseconds<8500){
        host.HostTick(encounter,turn,(_,act)=>act==first || act==command,(_,_)=>count++,(_,_)=>true);
        join.JoinTick(encounter,donor);
        Thread.Sleep(10);
    }
    Need(ready(),label);
}
Until(()=>host.DonorProof==donor,"volunteer's proof arrives before the fighter is attached");
turn=new DefenceBinding(1,2,1,new string('B',64),true,true,"wait,"+first+","+command);
Until(()=>join.State==DefenceState.Offered,"authenticated skill offer arrives on Join");
Need(!join.Request(encounter,join.Ticket,"attack:20841:40203") && join.Request(encounter,join.Ticket,first),"only the exact native offered skill can be requested");
Until(()=>join.State==DefenceState.Confirmed && count==1,"one selected skill is committed");
var oldTicket=join.Ticket;
turn=turn.Value with { Activation=2 };
Until(()=>join.State==DefenceState.Offered && join.Ticket!=oldTicket,"later Join activation receives its own ticket");
Need(!join.Request(encounter,oldTicket,command) && join.Request(encounter,join.Ticket,command),"first ticket cannot select the second skill");
Until(()=>join.State==DefenceState.Confirmed && join.LastConfirmed==command && count==2,"second selected skill commits once");
donor=donor.Replace("40202/1","40202/2");
Until(()=>host.State==DefenceState.Held && join.State==DefenceState.Held && count==2,"changed donor cannot reuse the encounter");
