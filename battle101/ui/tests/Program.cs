using System.Text.Json;
using HerosAdventureCoop;

var encounter = Guid.Parse("785dea27-719b-47cc-80da-2382bc0112d7");
var roster = new[]{
    new[]{100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1},
    new[]{-1,100401,0,0,4,0,138,138,590,590,0,0,0,0,0,1},
    new[]{20047,20047,1,1,8,3,68,68,1,1,0,0,0,0,0,1}
};
string Snapshot(int? turn, string result=null, int[][] rows=null) =>
    JsonSerializer.Serialize(new {v=1,turn,outcome=result,actors=rows??roster});
string Gate(string status="Offered",Guid? id=null,bool host=false,string ticket="test-token") =>
    JsonSerializer.Serialize(new {Host=host,State=status,Encounter=id??encounter,Ticket=ticket,Options=new[]{"wait","move:6:2","attack:20047"},Error=(string)null});
void Check(bool condition,string label)
{
    if(!condition) throw new InvalidOperationException(label);
    Console.WriteLine("PASS " + label);
}

var mine=JoinBattleView.Read(encounter,Snapshot(-1),Gate());
Check(mine.Turn=="Your turn" && mine.Ticket=="test-token" && mine.Join.Contains("138 / 138 HP") && mine.Enemy.Contains("68 / 68 HP"),"Join turn, offered command, authoritative roster and HP");
Check(JoinBattleView.Read(encounter,Snapshot(100401),Gate()).Ticket==null,"no input on Host turn");
Check(JoinBattleView.Read(encounter,Snapshot(null),Gate()).Ticket==null,"no input during scheduler handoff");
Check(JoinBattleView.Read(encounter,Snapshot(-1),Gate(id:Guid.NewGuid())).Ticket==null,"wrong encounter offer rejected");
Check(JoinBattleView.Read(encounter,Snapshot(-1),Gate(host:true)).Ticket==null,"Host gate rejected");
Check(JoinBattleView.Read(encounter,Snapshot(-1),Gate(ticket:"")).Ticket==null,"empty offer rejected");
Check(JoinBattleView.Read(encounter,Snapshot(-1),Gate("Held")).Ticket==null,"disconnect hold removes button");
Check(JoinBattleView.Read(encounter,Snapshot(-1),Gate("Requested")).Status.StartsWith("Action submitted"),"request remains pending until confirmation");
Check(JoinBattleView.Read(encounter,Snapshot(100401),Gate("Confirmed")).Status.Contains("confirmed"),"receipt confirmation survives turn handoff");
Check(JoinBattleView.Read(Guid.Empty,Snapshot(null,"Win"),null).Turn=="Victory","terminal victory survives channel close");
Check(JoinBattleView.Read(Guid.Empty,Snapshot(null,"Lose"),null).Turn=="Defeat","terminal defeat survives channel close");
Check(JoinBattleView.Read(encounter,Snapshot(100401,rows:new[]{roster[0],roster[2]}),Gate()).Ticket==null,"spectator gets no actionable command");
Check(JoinBattleView.Read(encounter,Snapshot(100401,rows:new[]{roster[0],roster[0]}),Gate())==null,"ambiguous roster rejected");
Check(JoinBattleView.Read(encounter,"{",Gate())==null,"malformed input rejected");

Check(mine.Options.Length==3 && mine.CommandLabel("attack:20047")=="Attack Shopkeeper" && mine.CommandLabel("attack:100401")==null && mine.CommandLabel("move:6:2")=="Move to (6, 2)", "native offers bind moves and only the active enemy");