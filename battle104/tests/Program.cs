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
MultipleBuildTests.Run(Need);
Need(NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[900123,30009,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out var lostForestViper) &&
    lostForestViper.Map==NormalEncounterBridge.LostForestMap && lostForestViper.Map==1400 &&
    lostForestViper.EnemyTemplate==NormalEncounterBridge.ViperTemplate && lostForestViper.EnemyTemplate==30009,
    "Class A Lost Forest viper 30009 (roaming map 1400, arena map 1001) is accepted");
Need(NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[900124,30008,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out var lostForestBoar) && lostForestBoar.EnemyTemplate==30008,
    "Class A Lost Forest boar 30008 is accepted");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":1400,"rmap":0,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[900123,30009,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out _),
    "arena-map value alone never scopes to Lost Forest; latched roaming map is required");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[40289,40289,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out _),
    "Class B scripted Role1-4 viper 40289 (isUnique) fails closed");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[15003,15003,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out _),
    "Class B boar boss 15003 fails closed");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":true,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[30009,30009,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out _),
    "story battle with a Class A template is rejected");
Need(NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[1000010,30009,1,1,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out var instantFriendlyViper) && instantFriendlyViper.Map==1400 && instantFriendlyViper.EnemyTemplate==30009,
    "real Lost Forest BattleMode.Instant (mode=1) viper 30009 with stale friendly=true classifies as Class A");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":1001,"rmap":1400,"mode":2,"friendly":true,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[30009,30009,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out _),
    "BattleMode.Duel (mode=2) is rejected as wild encounter");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":10190,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[30126,30126,1,0,8,3,68,68,1,1,0,0,0,0,0,1]]}""",
    out _),
    "removed placeholders 10190/30126 and missing roaming map fail closed");
Need(!NormalEncounterBridge.TryRead(
    """{"v":1,"map":20310,"rmap":20310,"mode":0,"friendly":false,"story":false,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[20841,20841,1,0,8,3,300,300,1,1,0,0,0,0,0,1]]}""",
    out _),
    "unique doctor encounter fails closed as unsupported normal encounter");
Need(WildEncounter.NativeReason(30009,"Animal",false,false)==null &&
     WildEncounter.NativeReason(31001,"Villager",false,false)==null &&
     WildEncounter.NativeReason(31001,"Neutual",false,false)==null &&
     WildEncounter.NativeReason(30009,"Functional",false,false)=="npcType-Functional" &&
     WildEncounter.NativeReason(30009,"Company",false,false)=="npcType-Company" &&
     WildEncounter.NativeReason(30009,"Player",false,false)=="npcType-Player" &&
     WildEncounter.NativeReason(30009,"Animal",true,false)=="isUnique" &&
     WildEncounter.NativeReason(30009,"Animal",false,true)=="hasBossIndicator" &&
     WildEncounter.NativeReason(30009,"Animal",false,false,surviveInInstantBattle:true)=="surviveInInstantBattle" &&
     WildEncounter.NativeReason(40289,"Animal",true,false)=="template-not-class-a",
     "native Host gate allows non-unique non-boss mobs and blocks Functional/Company/Player/unique/boss/story-surviving NPCs");
const string multiWild7 =
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[20001,20001,0,0,4,1,220,220,120,120,0,0,0,0,0,1],[20002,20002,0,0,4,2,190,190,100,100,0,0,0,0,0,1],[-1,100401,0,0,5,1,138,138,590,590,0,0,0,0,0,1],[900101,30009,1,1,8,3,68,68,10,10,0,0,0,0,0,1],[900102,30009,1,1,9,3,68,68,10,10,0,0,0,0,0,1],[900103,30008,1,1,8,4,95,95,10,10,0,0,0,0,0,1]]}""";
Need(System.Text.Encoding.UTF8.GetByteCount(multiWild7) < 2000 &&
     NormalEncounterBridge.TryRead(multiWild7, out var multi7) &&
     multi7.Map == 1400 && multi7.EnemyTemplate == 30009 &&
     BoundTurnSample.Matches(multiWild7, 1001, -1, 100401, 0, 5, 1, 138, 590) &&
     JoinBattleView.Read(Guid.Empty, multiWild7, null) is { } multiView &&
     multiView.CommandLabel("attack:900102:40201") == "Skill 40201 on Enemy 900102",
     "7-actor Lost Forest pack (Host+2 party+Join+3 Class A beasts) fits wire budget and passes bridge, turn sample and Join UI");
const string mixedPack5 =
    """{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"turn":100401,"control":1,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[20001,20001,0,0,4,1,220,220,120,120,0,0,0,0,0,1],[900101,30009,1,1,8,3,68,68,10,10,0,0,0,0,0,1],[900102,30009,1,1,9,3,68,68,10,10,0,0,0,0,0,1],[40289,40289,1,1,10,3,80,80,10,10,0,0,0,0,0,1]]}""";
Need(!NormalEncounterBridge.TryRead(mixedPack5, out _),
     "5-actor mixed pack (two Class A 30009 + one Class B 40289) fails closed");
var twelveActors = string.Join(",", Enumerable.Range(0, 12).Select(i =>
    i == 0 ? "[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1]" :
    i == 1 ? "[-1,100401,0,0,5,1,138,138,590,590,0,0,0,0,0,1]" :
    i < 6 ? $"[{20000+i},{20000+i},0,0,4,{i},200,200,100,100,0,0,0,0,0,1]" :
    $"[{900100+i},30009,1,1,8,{i},68,68,10,10,0,0,0,0,0,1]"));
string snap12 = $$"""{"v":1,"map":1001,"rmap":1400,"mode":0,"friendly":false,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[{{twelveActors}}]}""";
Need(System.Text.Encoding.UTF8.GetByteCount(snap12) < 2000 && NormalEncounterBridge.TryRead(snap12, out _),
     "12-actor max Class A wild snapshot stays safely under 2000-byte wire budget");
Need(WildEncounter.IsCombatParticipant(0, true, false) &&
     WildEncounter.IsCombatParticipant(1, true, false) &&
     WildEncounter.IsCombatParticipant(1, false, true) &&
     !WildEncounter.IsCombatParticipant(3, true, false) &&
     !WildEncounter.IsCombatParticipant(2, true, false) &&
     !WildEncounter.IsCombatParticipant(0, false, false) &&
     !WildEncounter.IsCombatParticipant(1, false, false),
     "combatant filter keeps Player/Enemy in battle or dead on battle and drops Neutral/Allie bystanders and non-battle actors");
Need(WildEncounter.ShouldPromoteInstantActorInBattle(1, true, false) &&
     !WildEncounter.ShouldPromoteInstantActorInBattle(1, true, true) &&
     !WildEncounter.ShouldPromoteInstantActorInBattle(2, false, false) &&
     !WildEncounter.ShouldPromoteInstantActorInBattle(0, true, false),
     "BattleMode.Instant Class A wild summon promotes IsInBattle=false->true without affecting Duel/Predefined or already-in-battle actors");
{
    var instantRoster = new[] { (0, true, false), (1, true, false), (1, true, false), (3, true, false) };
    int before = instantRoster.Count(x => WildEncounter.IsCombatParticipant(x.Item1, x.Item2, x.Item3));
    bool summonedInBattle = false;
    if (WildEncounter.ShouldPromoteInstantActorInBattle(1, true, summonedInBattle)) summonedInBattle = true;
    int after = instantRoster.Append((0, summonedInBattle, false)).Count(x => WildEncounter.IsCombatParticipant(x.Item1, x.Item2, x.Item3));
    Need(before == 3 && after == before + 1,
         "promoted BattleMode.Instant wild summon preserves combatRosterCount == roster.Count + 1 while still excluding Neutral bystanders");
}
var wildChar = new WildLoadout.Snapshot
{
    Template = 100401, Level = 5, Hp = 420, HpMax = 450, Ep = 310, EpMax = 350,
    Attack = 285, Defence = 190, Lightness = 135, Force = 1
};
wildChar.Skills.Add((40201, 3));
wildChar.Skills.Add((40202, 2));
wildChar.Skills.Add((40301, 1));
wildChar.Gear.Add((4063, 10002));
wildChar.Gear.Add((4096, 12008));
string wildEncoded = WildLoadout.Encode(wildChar);
Need(WildLoadout.Valid(wildEncoded) && wildEncoded.Length <= WildLoadout.Limit &&
     WildLoadout.TryParse(wildEncoded, out var wildParsed) &&
     wildParsed.Level == 5 && wildParsed.Hp == 420 && wildParsed.HpMax == 450 &&
     wildParsed.Ep == 310 && wildParsed.Skills.Count == 3 && wildParsed.Gear.Count == 2,
     "non-starter Lost Forest character W1 loadout encodes, validates, and round-trips with real HP/EP/skills/gear");
var zeroHpWild = new WildLoadout.Snapshot { Template = 100401, Level = 1, Hp = 0, HpMax = 100, Ep = 10, EpMax = 100 };
Need(string.IsNullOrEmpty(WildLoadout.Encode(zeroHpWild)) && !WildLoadout.Valid("W1.AAAA") && !WildLoadout.Valid(wildEncoded + "A"),
     "zero-HP and tampered W1 loadouts fail closed");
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
var donor="100401:"+new string('A',64)+";40201/1,40202/2;fixture";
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
Need(!join.Request(encounter,join.Ticket,"attack:20842:40202") &&
     !join.Request(encounter,join.Ticket,"attack:20841:40202:2") &&
     !join.Request(Guid.NewGuid(),join.Ticket,command),
     "cannot select a different target, override the signed rank, or reuse a different encounter");
Need(!join.Request(encounter,join.Ticket,"attack:20841:40203") && join.Request(encounter,join.Ticket,first),"only the exact native offered skill can be requested");
Until(()=>join.State==DefenceState.Confirmed && count==1,"one selected skill is committed");
var oldTicket=join.Ticket;
turn=turn.Value with { Activation=2 };
Until(()=>join.State==DefenceState.Offered && join.Ticket!=oldTicket,"later Join activation receives its own ticket");
Need(!join.Request(encounter,oldTicket,command) && join.Request(encounter,join.Ticket,command),"first ticket cannot select the second skill");
Until(()=>join.State==DefenceState.Confirmed && join.LastConfirmed==command && count==2,"second selected skill commits once");
donor=donor.Replace("40202/2","40202/1");
Until(()=>host.State==DefenceState.Held && join.State==DefenceState.Held && count==2,"changed donor cannot reuse the encounter");

// W1. wild materialize + Host->Join turn offer + action confirmation on a multi-actor roster (DonorProof == null)
int wildPort;
using (var chooser = new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) wildPort=((IPEndPoint)chooser.Client.LocalEndPoint!).Port;
var wildKey=Guid.NewGuid().ToString("N");
using var wildHost=new DefenceChannel(true,"127.0.0.1",wildPort,wildKey);
using var wildJoin=new DefenceChannel(false,"127.0.0.1",wildPort,wildKey);
var wildEncounter=Guid.NewGuid();
const string wildMove="move:6:1";
const string wildSkill1="attack:900101:40201";
const string wildSkill2="attack:900102:40301";
string wildChoices="wait,"+wildMove+","+wildSkill1+","+wildSkill2;
Need(WildLoadout.Valid(wildEncoded) && BattleChoices.ValidSet(wildChoices),
     "W1. wild loadout and multi-enemy wild choice set validate");
DefenceBinding? wildTurn=new DefenceBinding(1,2,1,new string('C',64),true,true,wildChoices);
int wildDispatches=0;
string wildLastDispatched=null;
void WildUntil(Func<bool> ready,string label)
{
    var timer=Stopwatch.StartNew();
    while(!ready() && timer.ElapsedMilliseconds<8500){
        wildHost.HostTick(wildEncounter,wildTurn,(_,act)=>act is "wait" or wildMove or wildSkill1 or wildSkill2,
            (_,act)=>{wildDispatches++;wildLastDispatched=act;},(_,_)=>true);
        wildJoin.JoinTick(wildEncounter,null);
        Thread.Sleep(10);
    }
    Need(ready(),label);
}
WildUntil(()=>wildJoin.State==DefenceState.Offered && wildHost.DonorProof==null && wildJoin.DonorProof==null,
    "W1. wild Host->Join turn offer arrives without LearnedDonor DonorProof");
string wildGateJson=$$"""{"Host":false,"Encounter":"{{wildEncounter}}","State":"Offered","Ticket":"{{wildJoin.Ticket}}","Error":null,"Options":["wait","{{wildMove}}","{{wildSkill1}}","{{wildSkill2}}"]}""";
var wildView=JoinBattleView.Read(wildEncounter,multiWild7,wildGateJson);
Need(wildView!=null && wildView.Ticket==wildJoin.Ticket && wildView.Options.Length==4 &&
     wildView.CommandLabel(wildSkill2)=="Skill 40301 on Enemy 900102",
     "JoinBattleView renders W1. multi-actor wild turn offer including non-starter skill on second enemy");
Need(wildJoin.Request(wildEncounter,wildJoin.Ticket,wildMove),"Join requests wild move without DonorProof");
WildUntil(()=>wildJoin.State==DefenceState.Confirmed && wildJoin.LastConfirmed==wildMove && wildDispatches==1 && wildLastDispatched==wildMove,
    "W1. wild move commits and confirms on multi-actor roster");
string wildMoveTicket=wildJoin.Ticket;
wildTurn=wildTurn.Value with { Choices="wait,"+wildSkill1+","+wildSkill2 };
WildUntil(()=>wildJoin.State==DefenceState.Offered && wildJoin.Ticket!=wildMoveTicket,
    "Host reopens post-move W1. attack offer on same activation");
Need(wildJoin.Request(wildEncounter,wildJoin.Ticket,wildSkill2),"Join requests W1. skill against second enemy");
WildUntil(()=>wildJoin.State==DefenceState.Confirmed && wildJoin.LastConfirmed==wildSkill2 && wildDispatches==2 && wildLastDispatched==wildSkill2 &&
          wildHost.State!=DefenceState.Held && wildJoin.State!=DefenceState.Held,
    "W1. wild skill on second enemy commits and confirms without hold");

// Instant wild encounter (mode=1, rmap=1400) with Join turn -1 and Wait-only offer (e.g. out of range)
const string instantWildTurnJson =
    """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,105,105,590,590,0,0,0,0,0,1],[-1,100401,0,0,25,14,105,105,590,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";
var instantEncounter = Guid.NewGuid();
string instantWaitGate = $$"""{"Host":false,"Encounter":"{{instantEncounter}}","State":"Offered","Ticket":"ticket-wait-1","Error":null,"Options":["wait","move:24,14"]}""".Replace("move:24,14","move:24:14");
var instantView = JoinBattleView.Read(instantEncounter, instantWildTurnJson, instantWaitGate);
Need(BoundTurnSample.Matches(instantWildTurnJson, 1001, -1, 100401, 0, 25, 14, 105, 590) &&
     instantView != null && instantView.Turn == "Your turn" && instantView.Join != null &&
     instantView.Join.Contains("105 / 105 HP", StringComparison.Ordinal) &&
     instantView.Ticket == "ticket-wait-1" && instantView.Options.SequenceEqual(new[] { "wait", "move:24:14" }),
     "BattleMode.Instant turn -1 sample matches and JoinBattleView exposes wait/move offers with Join HP");

// Stage 1 Native Mirror Battle lifecycle & snapshot diffing tests
{
    var mEnc = Guid.NewGuid();
    const string snapEnter =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":100401,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";
    const string snapClassB =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":100401,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[40289,40289,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";
    const string snapDuelMode =
        """{"v":1,"map":1001,"rmap":1400,"mode":2,"friendly":true,"story":false,"turn":100401,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";

    Need(!MirrorStateTracker.ShouldEnter(mEnc, false, true, 1400, false, false, snapEnter, out _, out _) &&
         !MirrorStateTracker.ShouldEnter(mEnc, true, false, 1400, false, false, snapEnter, out _, out _) &&
         !MirrorStateTracker.ShouldEnter(mEnc, true, true, 20310, false, false, snapEnter, out _, out _) &&
         !MirrorStateTracker.ShouldEnter(mEnc, true, true, 1400, true, false, snapEnter, out _, out _) &&
         !MirrorStateTracker.ShouldEnter(mEnc, true, true, 1400, false, true, snapEnter, out _, out _) &&
         !MirrorStateTracker.ShouldEnter(mEnc, true, true, 1400, false, false, snapClassB, out _, out _) &&
         !MirrorStateTracker.ShouldEnter(mEnc, true, true, 1400, false, false, snapDuelMode, out _, out _),
         "MirrorStateTracker.ShouldEnter rejects disabled/non-roaming/wrong-map/in-battle/dialog/ClassB/duel");

    Need(MirrorStateTracker.ShouldEnter(mEnc, true, true, 1400, false, false, snapEnter, out var initSnap, out _) &&
         initSnap != null && initSnap.CenterX == 26 && initSnap.CenterY == 14 && initSnap.Actors.Count == 2,
         "MirrorStateTracker.ShouldEnter accepts Class A Lost Forest rmap=1400 mode=1");

    var tracker = new MirrorStateTracker();
    var dEnter = tracker.Begin(mEnc, initSnap, snapEnter);
    Need(tracker.Active && dEnter.Added.Count == 2 && dEnter.TurnChanged && dEnter.NewTurn == 100401 && dEnter.ShouldLogSync,
         "MirrorStateTracker.Begin spawns Host + enemy and latches initial turn");

    // Host materializes Join (-1)
    const string snapAddJoin =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":100401,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,25,14,105,105,590,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";
    Need(MirrorSnapshot.TryParse(snapAddJoin, out var sAdd, out _), "parse snapAddJoin");
    var dAdd = tracker.Apply(sAdd, snapAddJoin);
    Need(dAdd != null && dAdd.Added.Count == 1 && dAdd.Added[0].InstanceId == -1 && dAdd.Moved.Count == 0 && dAdd.ShouldLogSync,
         "MirrorStateTracker.Apply detects materialized actor -1");

    // Duplicate raw snapshot returns null (no-op)
    Need(tracker.Apply(sAdd, snapAddJoin) == null, "MirrorStateTracker.Apply ignores unchanged snapshot");

    // Turn switches to -1 and -1 moves
    const string snapTurnAndMove =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,105,105,590,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";
    Need(MirrorSnapshot.TryParse(snapTurnAndMove, out var sMove, out _), "parse snapTurnAndMove");
    var dMove = tracker.Apply(sMove, snapTurnAndMove);
    Need(dMove != null && dMove.TurnChanged && dMove.NewTurn == -1 && dMove.Moved.Count == 1 && dMove.Moved[0].InstanceId == -1 && dMove.Moved[0].X == 24 && dMove.ShouldLogSync,
         "MirrorStateTracker.Apply detects turn switch to -1 and move to (24,14)");

    // v23 Cast event & damage delta snapshot parsing / diffing
    const string snapCastHit =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[1,-1,40201,18,12],"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,105,105,540,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,30,68,10,10,0,0,0,0,0,1]]}""";
    Need(MirrorSnapshot.TryParse(snapCastHit, out var sStats, out _) &&
         sStats.LastCast == new MirrorCastEvent(1, -1, 40201, 18, 12),
         "v23 MirrorSnapshot parses optional cast=[seq,attackerId,skillId,tx,ty]");
    var dStats = tracker.Apply(sStats, snapCastHit);
    Need(dStats != null && dStats.StatsChanged.Count == 2 && !dStats.TurnChanged && !dStats.ShouldLogSync &&
         dStats.Cast == new MirrorCastEvent(1, -1, 40201, 18, 12) &&
         dStats.Damaged.Count == 1 && dStats.Damaged[0] == (1000010, 38),
         "v23 MirrorStateTracker.Apply emits new castSeq once and computes visual damage delta");
    // Same castSeq on subsequent snapshot does NOT replay animation
    const string snapSameCast =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[1,-1,40201,18,12],"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,105,105,540,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,30,68,10,10,0,0,0,0,0,1]]}""";
    Need(MirrorSnapshot.TryParse(snapSameCast, out var sSameCast, out _) &&
         tracker.Apply(sSameCast, snapSameCast + " ") is { } dSameCast && dSameCast.Cast == null,
         "v23 MirrorStateTracker.Apply suppresses duplicate castSeq replay");

    // Enemy death (alive == 0)
    const string snapDeath =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,105,105,540,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,0,68,10,10,0,0,0,0,0,0]]}""";
    Need(MirrorSnapshot.TryParse(snapDeath, out var sDeath, out _), "parse snapDeath");
    var dDeath = tracker.Apply(sDeath, snapDeath);
    Need(dDeath != null && dDeath.Died.Count == 1 && dDeath.Died[0].InstanceId == 1000010 && dDeath.AliveCount == 2 && dDeath.ShouldLogSync,
         "MirrorStateTracker.Apply detects enemy death alive=0");

    // Terminal outcome, CLOSED, and link drop exit checks
    const string snapWin =
        """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":"Win","actors":[[100401,100401,0,0,26,14,138,138,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,105,105,540,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,0,68,10,10,0,0,0,0,0,0]]}""";
    Need(tracker.ShouldExit(mEnc, true, snapWin, null, out var rWin) && rWin == "outcome:Win" &&
         tracker.ShouldExit(mEnc, true, snapDeath, snapWin, out var rTerm) && rTerm == "outcome:Win" &&
         tracker.ShouldExit(Guid.Empty, true, null, null, out var rClosed) && rClosed == "closed" &&
         tracker.ShouldExit(mEnc, false, snapDeath, null, out var rDrop) && rDrop == "link-drop",
         "MirrorStateTracker.ShouldExit handles terminal outcome, CLOSED, and link-drop fallback");

    // Stage 2 MirrorInputMapper tests
    string offeredGate = $$"""{"Host":false,"Encounter":"{{mEnc}}","State":"Offered","Ticket":"tk-42","Error":null,"Options":["wait","move:24:14","attack:1000010:40202","attack:1000011"]}""";
    string appliedGate = $$"""{"Host":false,"Encounter":"{{mEnc}}","State":"Requested","Ticket":"tk-42","Error":null,"Options":["wait"]}""";
    Need(MirrorInputMapper.TryParseGateOffer(offeredGate, out var gateOffer) &&
         gateOffer.Encounter == mEnc && gateOffer.Ticket == "tk-42" && gateOffer.Options.Length == 4 &&
         !MirrorInputMapper.TryParseGateOffer(appliedGate, out _),
         "MirrorInputMapper.TryParseGateOffer parses Offered state and rejects non-Offered states");

    Need(MirrorInputMapper.TryParseMove("move:24:14", out int mx, out int my) && mx == 24 && my == 14 &&
         !MirrorInputMapper.TryParseMove("wait", out _, out _),
         "MirrorInputMapper.TryParseMove extracts grid coordinates");

    Need(MirrorInputMapper.ResolveMove(24, 14, gateOffer.Options, out var mvCmd, out _) && mvCmd == "move:24:14" &&
         !MirrorInputMapper.ResolveMove(23, 14, gateOffer.Options, out _, out var mvRej) && mvRej == "tile-not-offered",
         "MirrorInputMapper.ResolveMove allows offered tile and rejects unoffered tile");

    Need(MirrorInputMapper.ResolveAttack(1000010, 40202, gateOffer.Options, out var atkCmd1, out _) && atkCmd1 == "attack:1000010:40202" &&
         MirrorInputMapper.ResolveAttack(1000011, 40201, gateOffer.Options, out var atkCmd2, out _) && atkCmd2 == "attack:1000011" &&
         !MirrorInputMapper.ResolveAttack(1000011, 40202, gateOffer.Options, out _, out var atkRej1) && atkRej1 == "attack-not-offered" &&
         !MirrorInputMapper.ResolveAttack(999999, 40202, gateOffer.Options, out _, out var atkRej2) && atkRej2 == "attack-not-offered",
         "MirrorInputMapper.ResolveAttack maps attack:<id>:<skill> and starter shorthand attack:<id> strictly against offered options");

    Need(MirrorInputMapper.ResolveRest(gateOffer.Options, out var restCmd, out _) && restCmd == "wait" &&
         !MirrorInputMapper.ResolveRest(new[] { "move:24:14" }, out _, out var restRej) && restRej == "wait-not-offered",
         "MirrorInputMapper.ResolveRest maps Rest/Wait strictly against offered options");

    // Stage 3: Symmetric DefenceChannel reverse-direction test (Join as Authority -> Host as Guest)
    var revEnc = Guid.NewGuid();
    var revTok = Guid.NewGuid().ToString("N");
    int revPort;
    using (var p = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
        revPort = ((System.Net.IPEndPoint)p.Client.LocalEndPoint).Port;
    using var joinAuth = new DefenceChannel(true, "127.0.0.1", revPort, revTok);
    using var hostGuest = new DefenceChannel(false, "127.0.0.1", revPort, revTok);
    var revMoveProof = new DefenceBinding(1, 2, 1, new string('B', 64), true, true, "wait,move:24:15,move:25:15");
    var revMove2Proof = new DefenceBinding(1, 2, 1, new string('D', 64), true, true, "wait,move:25:15,attack:1000010");
    var revAtkProof = new DefenceBinding(1, 2, 1, new string('C', 64), true, true, "wait,attack:1000010");
    var revActiveProof = revMoveProof;
    string revDispatched = null;
    bool revConfirmed = false;
    void RevStep()
    {
        joinAuth.HostTick(revEnc, revActiveProof, (_, _) => true, (_, c) => { revDispatched = c; revConfirmed = true; }, (_, c) => revConfirmed && c == revDispatched);
        hostGuest.JoinTick(revEnc, null);
    }
    var revSw = System.Diagnostics.Stopwatch.StartNew();
    while (hostGuest.State != DefenceState.Offered && revSw.ElapsedMilliseconds < 4000) { RevStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Offered && hostGuest.Options == "wait,move:24:15,move:25:15",
         "Stage 3 symmetric DefenceChannel delivers reverse-direction move offer from Join-Authority to Host-Guest");
    Need(hostGuest.Request(revEnc, hostGuest.Ticket, "move:24:15"),
         "Stage 3 symmetric DefenceChannel accepts Host-Guest first move request");
    revSw.Restart();
    while (hostGuest.State != DefenceState.Confirmed && revSw.ElapsedMilliseconds < 4000) { RevStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Confirmed && revDispatched == "move:24:15",
         "Stage 3 symmetric DefenceChannel confirms Host-Guest first move on Join-Authority");
    revActiveProof = revMove2Proof;
    revDispatched = null;
    revConfirmed = false;
    revSw.Restart();
    while (hostGuest.State != DefenceState.Offered && revSw.ElapsedMilliseconds < 4000) { RevStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Offered && hostGuest.Options == "wait,move:25:15,attack:1000010" &&
         hostGuest.Request(revEnc, hostGuest.Ticket, "move:25:15"),
         "Stage 2+3 multi-step reposition: second move on same activation is offered and accepted before attack/wait");
    revSw.Restart();
    while (hostGuest.State != DefenceState.Confirmed && revSw.ElapsedMilliseconds < 4000) { RevStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Confirmed && revDispatched == "move:25:15",
         "Stage 2+3 multi-step reposition: second move on same activation confirms cleanly");
    revActiveProof = revAtkProof;
    revDispatched = null;
    revConfirmed = false;
    revSw.Restart();
    while (hostGuest.State != DefenceState.Offered && revSw.ElapsedMilliseconds < 4000) { RevStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Offered && hostGuest.Options == "wait,attack:1000010" &&
         hostGuest.Request(revEnc, hostGuest.Ticket, "attack:1000010"),
         "Stage 3 symmetric DefenceChannel reopens post-move attack offer and accepts Host-Guest attack");
    revSw.Restart();
    while (hostGuest.State != DefenceState.Confirmed && revSw.ElapsedMilliseconds < 4000) { RevStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Confirmed && revDispatched == "attack:1000010",
         "Stage 3 symmetric DefenceChannel confirms Host-Guest attack on Join-Authority");

    // Stage 3 regression (v20): Large 35-choice multi-move GATE OFFER stays within WithdrawalWire cap and delivers cleanly
    var bigOptionsList = new List<string> { "wait" };
    for (int dx = 0; dx < 34; dx++) bigOptionsList.Add($"move:{20 + (dx % 7)}:{10 + (dx / 7)}");
    string bigOptions = string.Join(",", bigOptionsList);
    Need(bigOptions.Length <= 750 && BattleChoices.ValidSet(bigOptions),
         "v20 large 35-choice multi-move offer fits within 750-char cap and passes BattleChoices.ValidSet");
    var bigEnc = Guid.NewGuid();
    var bigProof = new DefenceBinding(1, 2, 1, new string('E', 64), true, true, bigOptions);
    string bigDispatched = null;
    bool bigConfirmed = false;
    void BigStep()
    {
        joinAuth.HostTick(bigEnc, bigProof, (_, _) => true, (_, c) => { bigDispatched = c; bigConfirmed = true; }, (_, c) => bigConfirmed && c == bigDispatched);
        hostGuest.JoinTick(bigEnc, null);
    }
    revSw.Restart();
    while (hostGuest.State != DefenceState.Offered && revSw.ElapsedMilliseconds < 4000) { BigStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Offered && hostGuest.Options == bigOptions &&
         hostGuest.Request(bigEnc, hostGuest.Ticket, "move:25:14"),
         "v20 large 35-choice multi-move offer delivers over WithdrawalWire and accepts chosen tile");
    revSw.Restart();
    while (hostGuest.State != DefenceState.Confirmed && revSw.ElapsedMilliseconds < 4000) { BigStep(); System.Threading.Thread.Sleep(10); }
    Need(hostGuest.State == DefenceState.Confirmed && bigDispatched == "move:25:14",
         "v20 large 35-choice multi-move offer confirms cleanly");

    // Stage 4: r4 reward payload round-trip (with kexp), backward-compatible without kexp, deduplication ledger, and fail-closed mob filter
    var r4Enc = Guid.NewGuid();
    var r4Payload = new MirrorRewardPayload
    {
        Encounter = r4Enc,
        RoamingMap = 1400,
        BattleExp = 240,
        LivingExp = 35,
        Items = new[] { new RewardItemEntry(10101, 2), new RewardItemEntry(20205, 1) },
        Currencies = new[] { new RewardCurrencyEntry(0, 150) },
        Kills = new[] { new RewardKillEntry(30009, 18, 12), new RewardKillEntry(30008, 19, 13) },
        KungfuExp = new[] { new RewardKungfuExpEntry(40201, 35), new RewardKungfuExpEntry(40202, 20) }
    };
    string r4Json = r4Payload.Serialize();
    Need(r4Json.Length < 400 &&
         MirrorRewardPayload.TryParse(r4Json, out var r4Parsed, out var r4Err) && r4Err == null &&
         r4Parsed.Encounter == r4Enc && r4Parsed.RoamingMap == 1400 &&
         r4Parsed.BattleExp == 240 && r4Parsed.LivingExp == 35 &&
         r4Parsed.Items.Count == 2 && r4Parsed.Items[0] == new RewardItemEntry(10101, 2) &&
         r4Parsed.Currencies.Count == 1 && r4Parsed.Currencies[0] == new RewardCurrencyEntry(0, 150) &&
         r4Parsed.Kills.Count == 2 && r4Parsed.Kills[0] == new RewardKillEntry(30009, 18, 12) &&
         r4Parsed.Kills[1] == new RewardKillEntry(30008, 19, 13) &&
         r4Parsed.KungfuExp.Count == 2 && r4Parsed.KungfuExp[0] == new RewardKungfuExpEntry(40201, 35) &&
         r4Parsed.KungfuExp[1] == new RewardKungfuExpEntry(40202, 20),
         "Stage 4 r4 payload serializes compactly and round-trips with exp, kexp, items, currencies, and kills");

    // Backward compatibility: v21 r4 JSON without kexp property parses cleanly with empty KungfuExp
    string r4NoKexp = $$"""{"e":"{{r4Enc:N}}","rmap":1400,"bexp":120,"lexp":10,"items":[[10101,1]],"cur":[],"kills":[[30009,18,12]]}""";
    Need(MirrorRewardPayload.TryParse(r4NoKexp, out var r4Legacy, out var r4LegacyErr) && r4LegacyErr == null &&
         r4Legacy.BattleExp == 120 && r4Legacy.KungfuExp.Count == 0 &&
         !MirrorRewardPayload.TryParse($$"""{"e":"{{r4Enc:N}}","rmap":1400,"kexp":[[40201,0]]}""", out _, out _) &&
         !MirrorRewardPayload.TryParse($$"""{"e":"{{r4Enc:N}}","rmap":1400,"kexp":[[-1,10]]}""", out _, out _),
         "Stage 4 r4 parser is backward-compatible without kexp and fails closed on invalid kexp entries");

    // v23 Victory/Defeat banner synced exit state machine tests
    {
        var delay = new MirrorDelayedExit();
        var dEnc = Guid.NewGuid();
        Need(MirrorDelayedExit.IsDelayableOutcome("outcome:Win") &&
             MirrorDelayedExit.IsDelayableOutcome("outcome:Lose") &&
             !MirrorDelayedExit.IsDelayableOutcome("closed") &&
             !MirrorDelayedExit.IsDelayableOutcome("link-drop") &&
             !delay.Begin("closed", 1000) && !delay.Active,
             "MirrorDelayedExit only delays outcome:Win and outcome:Lose");

        // Click dismissal respects 500ms grace and exits cleanly with outcome:Win
        Need(delay.Begin("outcome:Win", 1000) && delay.Active && delay.ExitAtTick == 13000 &&
             !delay.ShouldExitNow(true, dEnc, dEnc, 1200, userDismissed: true, bannerFinished: false, out _) &&
             delay.ShouldExitNow(true, dEnc, dEnc, 1500, userDismissed: true, bannerFinished: false, out var clickReason) &&
             clickReason == "outcome:Win" && !delay.Active,
             "v23 MirrorDelayedExit honors user dismissal after 500ms grace and preserves outcome:Win");

        // CLOSED from Authority exits once banner finishes or after ClosedMinDisplayMs
        Need(delay.Begin("outcome:Win", 2000) &&
             !delay.ShouldExitNow(true, Guid.Empty, dEnc, 2500, userDismissed: false, bannerFinished: false, out _) &&
             delay.ShouldExitNow(true, Guid.Empty, dEnc, 2600, userDismissed: false, bannerFinished: true, out var closedBannerReason) &&
             closedBannerReason == "outcome:Win" && !delay.Active &&
             delay.Begin("outcome:Win", 3000) &&
             !delay.ShouldExitNow(true, Guid.Empty, dEnc, 4799, userDismissed: false, bannerFinished: false, out _) &&
             delay.ShouldExitNow(true, Guid.Empty, dEnc, 4800, userDismissed: false, bannerFinished: false, out var closedMinReason) &&
             closedMinReason == "outcome:Win" && !delay.Active,
             "v23 MirrorDelayedExit exits on Authority CLOSED after banner finishes or min display window");

        // 12s fallback timeout prevents soft-lock even while invitation stays open
        Need(delay.Begin("outcome:Lose", 5000) &&
             !delay.ShouldExitNow(true, dEnc, dEnc, 16999, userDismissed: false, bannerFinished: true, out _) &&
             delay.ShouldExitNow(true, dEnc, dEnc, 17000, userDismissed: false, bannerFinished: true, out var fallbackReason) &&
             fallbackReason == "outcome:Lose" && !delay.Active,
             "v25 MirrorDelayedExit enforces 12s fallback timeout to prevent soft-lock");

        // Link drop or new encounter aborts immediately
        Need(delay.Begin("outcome:Lose", 20000) &&
             delay.ShouldExitNow(false, dEnc, dEnc, 20100, userDismissed: false, bannerFinished: false, out var dropReason) &&
             dropReason == "link-drop" && !delay.Active &&
             delay.Begin("outcome:Win", 21000) &&
             delay.ShouldExitNow(true, Guid.NewGuid(), dEnc, 21100, userDismissed: false, bannerFinished: false, out var chgReason) &&
             chgReason == "encounter-changed" && !delay.Active,
             "v23 MirrorDelayedExit aborts immediately on link-drop or new encounter");
    }

    // Final wire format with |r4|, plain end| backward compat, and malformed r4 safety
    string wireWithR4 = "end|" + snapWin + "|r4|" + r4Json;
    Need(MirrorRewardPayload.TryParseFinal(wireWithR4, out var termWithR4, out var parsedFromWire, out var wireErr) &&
         termWithR4 == snapWin && parsedFromWire != null && parsedFromWire.Encounter == r4Enc && wireErr == null,
         "Stage 4 TryParseFinal extracts terminal state and r4 payload from end|<terminal>|r4|<json>");

    string wirePlain = "end|" + snapWin;
    Need(MirrorRewardPayload.TryParseFinal(wirePlain, out var termPlain, out var parsedPlain, out var plainErr) &&
         termPlain == snapWin && parsedPlain == null && plainErr == null,
         "Stage 4 TryParseFinal remains backward-compatible with plain end|<terminal>");

    string wireMalformed = "end|" + snapWin + "|r4|{bad-json";
    Need(MirrorRewardPayload.TryParseFinal(wireMalformed, out var termBad, out var parsedBad, out var badErr) &&
         termBad == snapWin && parsedBad == null && badErr != null,
         "Stage 4 TryParseFinal gracefully handles malformed r4 JSON without crashing or losing terminal state");

    Need(!MirrorRewardPayload.TryParse("""{"e":"00000000000000000000000000000000","rmap":1400,"bexp":10}""", out _, out _) &&
         !MirrorRewardPayload.TryParse($$"""{"e":"{{r4Enc:N}}","rmap":0,"bexp":10}""", out _, out _) &&
         !MirrorRewardPayload.TryParse($$"""{"e":"{{r4Enc:N}}","rmap":10190,"bexp":10}""", out _, out _) &&
         !MirrorRewardPayload.TryParse($$"""{"e":"{{r4Enc:N}}","rmap":1400,"bexp":-5}""", out _, out _) &&
         MirrorRewardPayload.TryParse($$"""{"e":"{{r4Enc:N}}","rmap":2001,"bexp":10}""", out var r4City, out _) && r4City.RoamingMap == 2001,
         "Stage 4+v37 r4 parser accepts any standard rmap (1400, 2001) and fails closed on empty encounter, invalid/world rmap, or negative exp");

    // AppliedEncounterLedger idempotency & bounded eviction
    var ledger = new AppliedEncounterLedger(capacity: 3);
    var e1 = Guid.NewGuid();
    var e2 = Guid.NewGuid();
    var e3 = Guid.NewGuid();
    var e4 = Guid.NewGuid();
    Need(!ledger.TryMarkApplied(Guid.Empty) &&
         ledger.TryMarkApplied(e1) && !ledger.TryMarkApplied(e1) && ledger.Contains(e1) &&
         ledger.TryMarkApplied(e2) && ledger.TryMarkApplied(e3) && ledger.Count == 3 &&
         ledger.TryMarkApplied(e4) && ledger.Count == 3 && !ledger.Contains(e1) && ledger.Contains(e4),
         "Stage 4 AppliedEncounterLedger enforces once-per-encounterId application with bounded eviction");

    // Strict fail-closed roaming mob despawn filter (Stage 4 + v37)
    Need(MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, false, true, "Animal", false, false, true, false) == null &&
         MirrorRewardPolicy.CheckMobCandidate(30008, true, false, 1400, 1400, false, true, "Animal", false, false, true, false) == null &&
         MirrorRewardPolicy.CheckMobCandidate(31001, true, false, 2001, 2001, false, true, "Villager", false, false, true, false) == null &&
         MirrorRewardPolicy.CheckMobCandidate(30009, false, false, 1400, 1400, false, true, "Animal", false, false, true, false) == "not-alive" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, true, 1400, 1400, false, true, "Animal", false, false, true, false) == "main-character" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 20310, 1400, false, true, "Animal", false, false, true, false) == "wrong-map-20310" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, true, true, "Animal", false, false, true, false) == "team-or-pet" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, false, false, null, false, false, true, false) == "no-template" &&
         MirrorRewardPolicy.CheckMobCandidate(31001, true, false, 2001, 2001, false, true, "Villager", false, false, couldAutoRespawn: false, surviveInInstantBattle: false) == "non-respawning-npc" &&
         MirrorRewardPolicy.CheckMobCandidate(31001, true, false, 2001, 2001, false, true, "Villager", false, false, couldAutoRespawn: true, surviveInInstantBattle: true) == "surviveInInstantBattle" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, false, true, "Functional", false, false, true, false) == "npcType-Functional" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, false, true, "Company", false, false, true, false) == "npcType-Company" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, false, true, "Animal", true, false, true, false) == "isUnique" &&
         MirrorRewardPolicy.CheckMobCandidate(30009, true, false, 1400, 1400, false, true, "Animal", false, true, true, false) == "hasBossIndicator" &&
         MirrorRewardPolicy.CheckMobCandidate(40289, true, false, 1400, 1400, false, true, "Animal", false, false, true, false) == "template-not-class-a" &&
         MirrorRewardPolicy.CheckMobCandidate(15003, true, false, 1400, 1400, false, true, "Animal", false, true, true, false) == "hasBossIndicator",
         "Stage 4+v37 MirrorRewardPolicy allows respawning generic mobs on matching standard maps and strictly protects unique/boss/non-respawning/Functional/Company/team/pet NPCs");

    // v24: W2 full loadout round-trip, W1 backward compat, payload budget trimming, ghp/gep vitals sync, flanking spawn
    {
        var w2 = new WildLoadout.Snapshot
        {
            Version = 2, Template = 100401, Level = 24,
            Hp = 1120, HpMax = 1480, Ep = 760, EpMax = 920,
            Attack = 640, Defence = 430, Lightness = 295, Force = 2,
            ActiveInternalKungfuId = 50101, ActiveUniqueKungfuId = 60201
        };
        w2.CoreStats[0] = 10; // 臂力
        w2.CoreStats[1] = 8;  // 体质
        w2.CoreStats[2] = 9;  // 敏捷
        w2.CoreStats[5] = 85; // 拳掌
        w2.Traits.AddRange(new[] { 1, 14, 27, 108, 305 });
        w2.GearV2.Add((4063, 10012, 3));
        w2.GearV2.Add((4096, 12015, 2));
        w2.GearV2.Add((4097, 13004, -1));
        w2.SkillsV2.Add((50101, 10, (byte)(WildLoadout.SkillFlagActiveInternal | WildLoadout.SkillFlagInternal)));
        w2.SkillsV2.Add((60201, 5, WildLoadout.SkillFlagActiveUnique));
        w2.SkillsV2.Add((40201, 10, 0));
        w2.SkillsV2.Add((40202, 8, 0));
        string w2Text = WildLoadout.EncodeV2(w2);
        Need(w2Text.StartsWith("W2.", StringComparison.Ordinal) &&
             w2Text.Length <= WildLoadout.MaxLimit &&
             WildLoadout.TryParse(w2Text, out var w2Parsed) &&
             w2Parsed.Version == 2 && w2Parsed.Level == 24 &&
             w2Parsed.Hp == 1120 && w2Parsed.HpMax == 1480 && w2Parsed.Ep == 760 && w2Parsed.EpMax == 920 &&
             w2Parsed.ActiveInternalKungfuId == 50101 && w2Parsed.ActiveUniqueKungfuId == 60201 &&
             w2Parsed.CoreStats.Count == 4 && w2Parsed.CoreStats[0] == 10 && w2Parsed.CoreStats[5] == 85 &&
             w2Parsed.Traits.SequenceEqual(new[] { 1, 14, 27, 108, 305 }) &&
             w2Parsed.GearV2.Count == 3 && w2Parsed.GearV2[0] == (4063, 10012, 3) &&
             w2Parsed.SkillsV2.Count == 4 && w2Parsed.SkillsV2[0].Id == 50101 && w2Parsed.SkillsV2[0].Level == 10 &&
             !WildLoadout.Valid(w2Text + "A"),
             "v24 W2 full loadout round-trips level/stats/traits/gear/skills/active-internal and rejects tampering");

        // W1 backward compatibility
        Need(WildLoadout.TryParse(wildEncoded, out var w1Compat) &&
             w1Compat.Version == 1 && w1Compat.SkillsV2.Count == 3 && w1Compat.GearV2.Count == 2,
             "v24 WildLoadout remains backward-compatible with W1 loadouts");

        // Deterministic overflow trimming under tight budget preserves core stats, traits, gear, active internal/unique
        var heavy = new WildLoadout.Snapshot
        {
            Version = 2, Template = 100401, Level = 50,
            Hp = 2000, HpMax = 2500, Ep = 1200, EpMax = 1500,
            Attack = 900, Defence = 700, Lightness = 450, Force = 1,
            ActiveInternalKungfuId = 50101, ActiveUniqueKungfuId = 60201
        };
        for (byte k = 0; k < WildLoadout.CoreStatKeys.Length; k++) heavy.CoreStats[k] = 50 + k;
        for (int t = 1; t <= 12; t++) heavy.Traits.Add(t * 10);
        heavy.GearV2.Add((4063, 10012, 5));
        heavy.GearV2.Add((4096, 12015, 4));
        heavy.SkillsV2.Add((50101, 10, (byte)(WildLoadout.SkillFlagActiveInternal | WildLoadout.SkillFlagInternal)));
        heavy.SkillsV2.Add((60201, 10, WildLoadout.SkillFlagActiveUnique));
        heavy.SkillsV2.Add((40201, 10, 0));
        for (int i = 0; i < 25; i++) heavy.SkillsV2.Add((41000 + i, 5, 0));
        string fullHeavy = WildLoadout.EncodeV2(heavy, WildLoadout.MaxLimit);
        int tightBudget = fullHeavy.Length - 60;
        string trimmed = WildLoadout.EncodeV2(heavy, tightBudget);
        Need(!string.IsNullOrEmpty(trimmed) && trimmed.Length <= tightBudget &&
             WildLoadout.TryParse(trimmed, out var trimmedParsed) &&
             trimmedParsed.CoreStats.Count == WildLoadout.CoreStatKeys.Length &&
             trimmedParsed.Traits.Count == 12 && trimmedParsed.GearV2.Count == 2 &&
             trimmedParsed.SkillsV2.Any(x => x.Id == 50101) &&
             trimmedParsed.SkillsV2.Any(x => x.Id == 60201) &&
             trimmedParsed.SkillsV2.Any(x => x.Id == 40201) &&
             trimmedParsed.SkillsV2.Count < heavy.SkillsV2.Count,
             "v24 W2 payload budget deterministically trims overflow skills while preserving core stats, traits, gear, and active skills");

        // r4 ghp/gep parsing, fallback to terminal snapshot (Lose), clamping, and once-per-encounterId dedup
        var vEnc = Guid.NewGuid();
        var r4WithVitals = new MirrorRewardPayload
        {
            Encounter = vEnc, RoamingMap = 1400, BattleExp = 120, LivingExp = 10,
            GuestHp = 63, GuestEp = 410
        };
        string r4VitalsJson = r4WithVitals.Serialize();
        Need(MirrorRewardPayload.TryParse(r4VitalsJson, out var parsedVitals, out _) &&
             parsedVitals.GuestHp == 63 && parsedVitals.GuestEp == 410 &&
             !MirrorRewardPayload.TryParse($$"""{"e":"{{vEnc:N}}","rmap":1400,"ghp":-1,"gep":10}""", out _, out _),
             "v24 r4 payload round-trips optional ghp/gep and rejects negative vitals");

        const string snapLose =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":1000010,"control":0,"outcome":"Lose","actors":[[100401,100401,0,0,26,14,0,138,590,590,0,0,0,0,0,0],[-1,100401,0,0,25,14,0,105,320,590,0,0,0,0,0,0],[1000010,30009,1,1,24,14,22,68,10,10,0,0,0,0,0,1]]}""";
        Need(MirrorSnapshot.TryParse(snapLose, out var loseSnap, out _) &&
             MirrorVitalsPolicy.TryResolveGuestVitals(parsedVitals, loseSnap, out int rHp, out int rEp, out var rSrc) &&
             rHp == 63 && rEp == 410 && rSrc == "r4" &&
             MirrorVitalsPolicy.TryResolveGuestVitals(null, loseSnap, out int lHp, out int lEp, out var lSrc) &&
             lHp == 0 && lEp == 320 && lSrc == "snapshot",
             "v24 MirrorVitalsPolicy resolves ghp/gep from r4 first and falls back to terminal snapshot on Lose");

        MirrorVitalsPolicy.ClampVitals(0, 9999, 105, 590, out int cHp0, out int cEpHigh);
        MirrorVitalsPolicy.ClampVitals(500, -5, 105, 590, out int cHpHigh, out int cEpNeg);
        Need(cHp0 == 1 && cEpHigh == 590 && cHpHigh == 105 && cEpNeg == 0,
             "v24 MirrorVitalsPolicy clamps HP to [1, localMaxHp] (no roaming soft-lock) and EP to [0, localMaxEp]");

        var vitalsLedger = new AppliedEncounterLedger();
        Need(vitalsLedger.TryMarkApplied(vEnc) && !vitalsLedger.TryMarkApplied(vEnc),
             "v24 vitals ledger enforces once-per-encounterId writeback");

        // Flanking spawn selection prefers enemy-facing in-zone tile over behind-Host bottom-left tile
        var spawnCands = new (int X, int Y, bool InZone)[]
        {
            (9, 10, true),   // behind Host relative to enemy at (14, 10)
            (10, 9, true),   // flank south
            (10, 11, true),  // flank north
            (11, 10, true),  // front toward enemy
            (12, 10, false)  // closer to enemy but outside instantBattleZone
        };
        int chosen = WildEncounter.SelectFlankingSpawnIndex(10, 10, spawnCands, new[] { (14, 10) }, preferBattleZone: true);
        Need(chosen == 3, "v24 SelectFlankingSpawnIndex chooses enemy-facing in-zone tile (11,10) instead of behind-Host (9,10)");
    }

    // v25: W2 percent-modifier stat compensation & real-time MirrorPresentationQueue ordering (Move -> Cast -> Hit -> Knockout -> ResultBanner)
    {
        // Reproduces v24 bug: desired=142, current=71 under -50% (难度修正_0) needs +142 base delta (not +71 which gave 107)
        decimal deltaHalf = WildLoadout.ComputeStatCompensation(142, 71, -0.5m);
        int finalHalf = (int)Math.Round((142m + deltaHalf) * 0.5m, MidpointRounding.AwayFromZero);
        decimal deltaBuff = WildLoadout.ComputeStatCompensation(250, 200, 0.25m);
        int finalBuff = (int)Math.Round((160m + deltaBuff) * 1.25m, MidpointRounding.AwayFromZero);
        Need(deltaHalf == 142m && finalHalf == 142 &&
             deltaBuff == 40m && finalBuff == 250 &&
             WildLoadout.ComputeStatCompensation(142, 142, -0.5m) == 0m,
             "v25 ComputeStatCompensation matches exact W2 MaxHp/MaxEp under negative and positive percent modifiers");

        // Presentation queue ordering & pacing: Move -> Cast -> Hit(death) -> TurnFocus -> Knockout -> ResultBanner
        var pq = new MirrorPresentationQueue();
        var diff = new MirrorDiff { Cast = new MirrorCastEvent(1, -1, 40202, 18, 12), TurnChanged = true, NewTurn = 100401 };
        diff.Moved.Add(new MirrorActorState(-1, 100401, 0, false, 17, 12, 142, 142, 590, 590, true));
        diff.Damaged.Add((1000010, 68));
        diff.Died.Add(new MirrorActorState(1000010, 30009, 1, true, 18, 12, 0, 68, 10, 10, false));
        pq.EnqueueDiff(diff, id => id == -1 ? (15, 12) : ((int, int)?)null);
        Need(pq.EnqueueEnding("outcome:Win") && !pq.EnqueueEnding("outcome:Win") && pq.EndingQueued,
             "v25 MirrorPresentationQueue enqueues Knockout -> ResultBanner once per encounter");

        long t = 1000;
        Need(pq.TryDequeueReady(t, out var s1) && s1.Kind == MirrorPresentationStepKind.Move && s1.DurationMs == 170 &&
             !pq.TryDequeueReady(t + 169, out _) && pq.IsBusy(t + 169),
             "v26 MirrorPresentationQueue paces Move step at native 1x speed (2 tiles = 170ms) before Cast");
        t += 170;
        Need(pq.TryDequeueReady(t, out var s2) && s2.Kind == MirrorPresentationStepKind.Cast && s2.CastEvent?.SkillId == 40202 &&
             !pq.TryDequeueReady(t + MirrorPresentationQueue.CastWindupMs - 1, out _),
             "v25 MirrorPresentationQueue paces Cast windup before Hit impact");
        t += MirrorPresentationQueue.CastWindupMs;
        Need(pq.TryDequeueReady(t, out var s3) && s3.Kind == MirrorPresentationStepKind.Hit &&
             s3.Damaged.Count == 1 && s3.Died.Count == 1 && s3.DurationMs == MirrorPresentationQueue.DeathRecoveryMs &&
             !pq.TryDequeueReady(t + MirrorPresentationQueue.DeathRecoveryMs - 1, out _),
             "v25 MirrorPresentationQueue plays Hit + Death animation recovery before Knockout");
        t += MirrorPresentationQueue.DeathRecoveryMs;
        Need(pq.TryDequeueReady(t, out var s4) && s4.Kind == MirrorPresentationStepKind.TurnFocus &&
             pq.TryDequeueReady(t, out var s5) && s5.Kind == MirrorPresentationStepKind.Knockout && s5.OutcomeReason == "outcome:Win" &&
             !pq.TryDequeueReady(t + MirrorPresentationQueue.KnockoutDurationMs - 1, out _),
             "v25 MirrorPresentationQueue plays Knockout beat before Victory Banner");
        t += MirrorPresentationQueue.KnockoutDurationMs;
        Need(pq.TryDequeueReady(t, out var s6) && s6.Kind == MirrorPresentationStepKind.ResultBanner && s6.OutcomeReason == "outcome:Win" &&
             !pq.IsBusy(t),
             "v25 MirrorPresentationQueue emits ResultBanner after Knockout finishes");

        // Link-drop reset clears all pending animations immediately
        pq.EnqueueDiff(diff);
        pq.EnqueueEnding("outcome:Lose");
        pq.Reset();
        Need(pq.Count == 0 && !pq.EndingQueued && !pq.IsBusy(0),
             "v25 MirrorPresentationQueue.Reset clears pending steps and ending state on link-drop");
    }

    // v26: W2 Crit basis points round-trip & hits=[[targetId,dmg,flags]] parsing + presentation step propagation
    {
        var w2Crit = new WildLoadout.Snapshot
        {
            Version = 2, Template = 100401, Level = 5,
            Hp = 142, HpMax = 142, Ep = 590, EpMax = 590,
            Attack = 240, Defence = 165, Lightness = 95, Force = 0
        };
        w2Crit.CoreStats[WildLoadout.CritStatIndex] = 850; // 8.50%
        string w2CritEnc = WildLoadout.EncodeV2(w2Crit);
        Need(WildLoadout.TryParse(w2CritEnc, out var w2CritParsed) &&
             w2CritParsed.CoreStats.TryGetValue(WildLoadout.CritStatIndex, out int critBps) && critBps == 850,
             "v26 W2 encodes and round-trips exact Crit rate in basis points (index 16)");

        const string snapHits =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[2,-1,40202,18,12],"hits":[[1000010,42,3],[1000011,0,8],[1000012,15,20]],"actors":[[100401,100401,0,0,26,14,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,142,142,540,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,26,68,10,10,0,0,0,0,0,1]]}""";
        Need(MirrorSnapshot.TryParse(snapHits, out var hitsSnap, out _) &&
             hitsSnap.LastHits.Count == 3 &&
             hitsSnap.LastHits[0].TargetId == 1000010 && hitsSnap.LastHits[0].Damage == 42 &&
             hitsSnap.LastHits[0].IsCrit && hitsSnap.LastHits[0].IsBack && !hitsSnap.LastHits[0].IsDodge &&
             hitsSnap.LastHits[1].IsDodge && hitsSnap.LastHits[1].Damage == 0 &&
             hitsSnap.LastHits[2].IsSide && hitsSnap.LastHits[2].IsBlock,
             "v26 MirrorSnapshot parses hits=[[targetId,dmg,flags]] bitmask (Crit/Back/Side/Dodge/Block)");

        var ht = new MirrorStateTracker();
        ht.Begin(Guid.NewGuid(), initSnap, snapEnter);
        var hDiff = ht.Apply(hitsSnap, snapHits);
        var hpq = new MirrorPresentationQueue();
        hpq.EnqueueDiff(hDiff);
        Need(hDiff != null && hDiff.Hits.Count == 3 &&
             hpq.TryDequeueReady(1000, out var cStep) && cStep.Kind == MirrorPresentationStepKind.Cast &&
             hpq.TryDequeueReady(1000 + MirrorPresentationQueue.CastWindupMs, out var hStep) &&
             hStep.Kind == MirrorPresentationStepKind.Hit && hStep.Hits.Count == 3 && hStep.Hits[0].IsCrit,
             "v26 MirrorStateTracker and MirrorPresentationQueue propagate hits flags into Hit step");
    }

    // v27: Full W2 secondary combat stats, delayed hits on subsequent snapshot for same castSeq, and CurMapId==0 defer policy
    {
        var w2Full = new WildLoadout.Snapshot
        {
            Version = 2, Template = 100401, Level = 10,
            Hp = 320, HpMax = 320, Ep = 700, EpMax = 700,
            Attack = 380, Defence = 240, Lightness = 160, Force = 1
        };
        w2Full.CoreStats[WildLoadout.CritStatIndex] = 1250;     // 12.5%
        w2Full.CoreStats[WildLoadout.HitStatIndex] = 10400;     // 104.0%
        w2Full.CoreStats[WildLoadout.DodgeStatIndex] = 950;     // 9.5%
        w2Full.CoreStats[WildLoadout.ParryStatIndex] = 1100;    // 11.0%
        w2Full.CoreStats[WildLoadout.ComboStatIndex] = 800;     // 8.0%
        w2Full.CoreStats[WildLoadout.CounterStatIndex] = 650;   // 6.5%
        w2Full.CoreStats[WildLoadout.AntiCritStatIndex] = 400;  // 4.0%
        w2Full.CoreStats[WildLoadout.ExtraDmgStatIndex] = 8000; // -20% fatigue
        w2Full.CoreStats[WildLoadout.QiSpeedStatIndex] = 112;
        w2Full.CoreStats[WildLoadout.MoveStatIndex] = 4;
        string w2FullEnc = WildLoadout.EncodeV2(w2Full);
        Need(w2FullEnc.Length <= WildLoadout.MaxLimit &&
             WildLoadout.TryParse(w2FullEnc, out var w2FullParsed) &&
             w2FullParsed.CoreStats[WildLoadout.HitStatIndex] == 10400 &&
             w2FullParsed.CoreStats[WildLoadout.DodgeStatIndex] == 950 &&
             w2FullParsed.CoreStats[WildLoadout.ParryStatIndex] == 1100 &&
             w2FullParsed.CoreStats[WildLoadout.ComboStatIndex] == 800 &&
             w2FullParsed.CoreStats[WildLoadout.CounterStatIndex] == 650 &&
             w2FullParsed.CoreStats[WildLoadout.AntiCritStatIndex] == 400 &&
             w2FullParsed.CoreStats[WildLoadout.ExtraDmgStatIndex] == 8000 &&
             w2FullParsed.CoreStats[WildLoadout.QiSpeedStatIndex] == 112 &&
             w2FullParsed.CoreStats[WildLoadout.MoveStatIndex] == 4,
             "v27 W2 encodes and round-trips all secondary combat stats within wire budget");

        // Delayed hits arriving 1 snapshot after castSeq still emit once and never duplicate
        const string snapCastOnly =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[5,-1,40201,18,12],"hits":null,"actors":[[100401,100401,0,0,26,14,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,142,142,570,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,68,68,10,10,0,0,0,0,0,1]]}""";
        const string snapDelayedHits =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[5,-1,40201,18,12],"hits":[[1000010,28,4]],"actors":[[100401,100401,0,0,26,14,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,142,142,570,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,40,68,10,10,0,0,0,0,0,1]]}""";
        var dt = new MirrorStateTracker();
        dt.Begin(Guid.NewGuid(), initSnap, snapEnter);
        Need(MirrorSnapshot.TryParse(snapCastOnly, out var sCastOnly, out _), "v27 parse cast-only snapshot");
        Need(MirrorSnapshot.TryParse(snapDelayedHits, out var sDelayedHits, out _), "v27 parse delayed hits snapshot");
        var d1 = dt.Apply(sCastOnly, snapCastOnly);
        var d2 = dt.Apply(sDelayedHits, snapDelayedHits);
        var d3 = dt.Apply(sDelayedHits, snapDelayedHits + " ");
        Need(d1 != null && d1.Cast?.Seq == 5 && d1.Hits.Count == 0 &&
             d2 != null && d2.Cast == null && d2.Hits.Count == 1 && d2.Hits[0].IsSide && d2.Hits[0].Damage == 28 &&
             d3 != null && d3.Hits.Count == 0,
             "v27 MirrorStateTracker emits delayed hits once on subsequent snapshot for same castSeq without duplicate replay");

        // CurMapId==0 defers reward apply instead of skipping; real mismatch skips
        Need(MirrorRewardPolicy.CheckRoamingMapReady(0, 1400) == MirrorRewardSyncOutcome.Deferred &&
             MirrorRewardPolicy.CheckRoamingMapReady(1400, 1400) == MirrorRewardSyncOutcome.Applied &&
             MirrorRewardPolicy.CheckRoamingMapReady(20310, 1400) == MirrorRewardSyncOutcome.Skipped,
             "v27 MirrorRewardPolicy defers when CurMapId==0 and only skips on real loaded map mismatch");
    }

    // v28: 1:1 BattleView fx presentation relay parsing, fxSeq deduplication, wire cap, and save-reload state reset
    {
        const string snapFx1 =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[6,-1,40201,18,12],"fx":[[1,2,-1,"Scoundrel Fist",-1,"",0],[2,4,-1,"attack",1],[3,3,"eff_fist_01",18,12,1,1],[4,5,1000010],[5,1,1000010,"Critical 193",-13107201,135,1],[6,6,-1,2],[7,7]],"actors":[[100401,100401,0,0,26,14,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,24,14,142,142,570,590,0,0,0,0,0,1],[1000010,30009,1,1,18,12,0,68,10,10,0,0,0,0,0,0]]}""";
        Need(System.Text.Encoding.UTF8.GetByteCount(snapFx1) < 2000, "v28 fx snapshot fits under 2000-byte wire cap");
        Need(MirrorSnapshot.TryParse(snapFx1, out var fxSnap1, out _) &&
             fxSnap1.FxEvents.Count == 7 &&
             fxSnap1.FxEvents[0].Kind == MirrorFxKind.KungfuBanner && fxSnap1.FxEvents[0].Text == "Scoundrel Fist" &&
             fxSnap1.FxEvents[1].Kind == MirrorFxKind.Anim && fxSnap1.FxEvents[1].Text == "attack" &&
             fxSnap1.FxEvents[2].Kind == MirrorFxKind.Vfx && fxSnap1.FxEvents[2].Text == "eff_fist_01" && fxSnap1.FxEvents[2].HasHit &&
             fxSnap1.FxEvents[3].Kind == MirrorFxKind.HitFlash && fxSnap1.FxEvents[3].ActorId == 1000010 &&
             fxSnap1.FxEvents[4].Kind == MirrorFxKind.Text && fxSnap1.FxEvents[4].Text == "Critical 193" && fxSnap1.FxEvents[4].ShowMegaBlow &&
             fxSnap1.FxEvents[5].Kind == MirrorFxKind.Dodge && fxSnap1.FxEvents[5].Dir == 2 &&
             fxSnap1.FxEvents[6].Kind == MirrorFxKind.Knockout,
             "v28 MirrorSnapshot parses all 7 native BattleView fx event kinds safely under wire cap");

        var fxt = new MirrorStateTracker();
        fxt.Begin(Guid.NewGuid(), initSnap, snapEnter);
        var fd1 = fxt.Apply(fxSnap1, snapFx1);
        var fd2 = fxt.Apply(fxSnap1, snapFx1 + " ");
        Need(fd1 != null && fd1.FxEvents.Count == 7 && fxt.HasNativeFx &&
             fd2 != null && fd2.FxEvents.Count == 0,
             "v28 MirrorStateTracker deduplicates fx events strictly by monotonic fxSeq");

        // Save-reload state reset ensures a prior Lose never leaks into a subsequent Win
        var reloadDelay = new MirrorDelayedExit();
        var reloadPq = new MirrorPresentationQueue();
        var reloadLedger = new AppliedEncounterLedger();
        var encLose = Guid.NewGuid();
        reloadLedger.TryMarkApplied(encLose);
        reloadDelay.Begin("outcome:Lose", 1000);
        reloadPq.EnqueueEnding("outcome:Lose");
        fxt.Reset();
        reloadDelay.Reset();
        reloadPq.Reset();
        reloadLedger.Clear();
        Need(!fxt.Active && !fxt.HasNativeFx && !reloadDelay.Active && !reloadPq.EndingQueued &&
             reloadLedger.Count == 0 && reloadPq.EnqueueEnding("outcome:Win") && reloadPq.EndingReason == "outcome:Win",
             "v28 save-reload reset clears Lose state cleanly so subsequent Win never loops into Defeat");
    }

    // v29: Guest (-1) lethal blow timeline — outcome="Win" arrives before delayed lethal fx & kind=7 KNOCKOUT
    {
        var enc = Guid.NewGuid();
        var tr = new MirrorStateTracker();
        var pq = new MirrorPresentationQueue();
        var de = new MirrorDelayedExit();

        const string snapStart =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":1,"outcome":null,"actors":[[100401,100401,0,0,41,40,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,42,40,142,142,590,590,0,0,0,0,0,1],[1000019,30008,1,1,43,40,110,110,10,10,0,0,0,0,0,1]]}""";
        Need(MirrorSnapshot.TryParse(snapStart, out var sStart, out _), "v29 parse initial boar 1000019 snapshot");
        tr.Begin(enc, sStart, snapStart);

        // Snapshot 1 (rev=24): Guest (-1) lands killing blow; BattleComplete sets outcome="Win" & alive=0
        // BEFORE lethal VFX / Critical 221 / HitEffect / kind=7 KNOCKOUT coroutines fire.
        const string snapRev24 =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":0,"outcome":"Win","cast":[6,-1,40201,43,40],"fx":[[13,2,-1,"Scoundrel Fist",-1,"",0],[14,4,-1,"Attack1",1]],"actors":[[100401,100401,0,0,41,40,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,42,40,142,142,570,590,0,0,0,0,0,1],[1000019,30008,1,1,43,40,0,110,10,10,0,0,0,0,0,0]]}""";
        Need(MirrorSnapshot.TryParse(snapRev24, out var s24, out _) && s24.HasTerminalOutcome &&
             tr.ShouldExit(enc, true, snapRev24, null, out var r24) && r24 == "outcome:Win",
             "v29 rev=24 carries outcome:Win with partial fx (no kind=7 KNOCKOUT yet)");
        var d24 = tr.Apply(s24, snapRev24);
        Need(d24 != null && d24.FxEvents.Count == 2 && d24.Died.Count == 1 && tr.HasNativeFx,
             "v29 rev=24 applies initial cast fx and enemy death");
        pq.EnqueueDiff(d24, hasNativeFx: tr.HasNativeFx);

        long t = 1000;
        Need(pq.BeginEnding("outcome:Win", t, waitForLethalFx: true) &&
             pq.WaitingLethalFx && pq.EndingPending && !pq.EndingQueued && !de.Active,
             "v29 BeginEnding enters WaitingLethalFx instead of exiting or showing banner before lethal fx arrive");

        // Drain Hit step (0ms recovery under HasNativeFx) — still waiting for lethal fx, NO Knockout/Banner/Exit yet
        Need(pq.TryDequeueReady(t, out var hit24) && hit24.Kind == MirrorPresentationStepKind.Hit && hit24.DurationMs == 0 &&
             !pq.TryDequeueReady(t + 200, out _) && !pq.TickEndingWait(t + 200) && pq.WaitingLethalFx && !de.Active,
             "v29 Hit step updates HP/death immediately under HasNativeFx while WaitingLethalFx holds ending open");

        // Snapshot 2 (rev=25, 250ms later): Delayed lethal fx arrive with VFX 109, Back attack, Critical 221, HitEffect, and [18,7] KNOCKOUT!
        const string snapRev25 =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":true,"story":false,"turn":-1,"control":0,"outcome":"Win","cast":[6,-1,40201,43,40],"fx":[[13,2,-1,"Scoundrel Fist",-1,"",0],[14,4,-1,"Attack1",1],[15,3,"109",43,40,1,1],[16,1,1000019,"<#FF793E>Critical<size=+24>221",-1,135,1],[17,5,1000019],[18,7]],"actors":[[100401,100401,0,0,41,40,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,42,40,142,142,570,590,0,0,0,0,0,1],[1000019,30008,1,1,43,40,0,110,10,10,0,0,0,0,0,0]]}""";
        t += 250;
        Need(MirrorSnapshot.TryParse(snapRev25, out var s25, out _), "v29 parse rev=25 delayed lethal fx");
        var d25 = tr.Apply(s25, snapRev25);
        Need(d25 != null && d25.FxEvents.Count == 4 &&
             d25.FxEvents[0].Kind == MirrorFxKind.Vfx && d25.FxEvents[0].Text == "109" &&
             d25.FxEvents[1].Kind == MirrorFxKind.Text && d25.FxEvents[1].ActorId == 1000019 &&
             d25.FxEvents[2].Kind == MirrorFxKind.HitFlash && d25.FxEvents[2].ActorId == 1000019 &&
             d25.FxEvents[3].Kind == MirrorFxKind.Knockout,
             "v29 rev=25 delivers delayed VFX 109, Critical 221, HitEffect, and kind=7 KNOCKOUT while EndingPending");

        // kind=7 KNOCKOUT ends WaitingLethalFx and enqueues Knockout -> ResultBanner
        Need(pq.NotifyKnockoutFx(t) && !pq.WaitingLethalFx && pq.EndingQueued && pq.KnockoutFxSeen,
             "v29 kind=7 KNOCKOUT transitions WaitingLethalFx -> EndingQueued");
        Need(pq.TryDequeueReady(t, out var koStep) && koStep.Kind == MirrorPresentationStepKind.Knockout &&
             !pq.TryDequeueReady(t + MirrorPresentationQueue.KnockoutDurationMs - 1, out _),
             "v29 Knockout plays full KnockoutDurationMs before ResultBanner");
        t += MirrorPresentationQueue.KnockoutDurationMs;
        Need(pq.TryDequeueReady(t, out var bannerStep) && bannerStep.Kind == MirrorPresentationStepKind.ResultBanner &&
             bannerStep.OutcomeReason == "outcome:Win" &&
             de.Begin(bannerStep.OutcomeReason, t) && de.Active,
             "v29 ResultBanner displays after Knockout and activates MirrorDelayedExit");
        Need(!de.ShouldExitNow(true, enc, enc, t + 200, userDismissed: false, bannerFinished: false, out _) &&
             de.ShouldExitNow(true, Guid.Empty, enc, t + MirrorDelayedExit.ClosedMinDisplayMs, userDismissed: false, bannerFinished: false, out var exitRsn) &&
             exitRsn == "outcome:Win",
             "v29 MirrorDelayedExit exits cleanly with outcome:Win only after Banner display window");

        // Fallback cap: if kind=7 KNOCKOUT never arrives (e.g. Lose), WaitingLethalFx releases after LethalFxWaitTimeoutMs (950ms)
        var pqCap = new MirrorPresentationQueue();
        Need(pqCap.BeginEnding("outcome:Lose", 5000, waitForLethalFx: true) &&
             !pqCap.TickEndingWait(5000 + MirrorPresentationQueue.LethalFxWaitTimeoutMs - 1) && pqCap.WaitingLethalFx &&
             pqCap.TickEndingWait(5000 + MirrorPresentationQueue.LethalFxWaitTimeoutMs) && !pqCap.WaitingLethalFx && pqCap.EndingQueued &&
             pqCap.TryDequeueReady(5000 + MirrorPresentationQueue.LethalFxWaitTimeoutMs, out var capKo) && capKo.Kind == MirrorPresentationStepKind.Knockout,
             "v29 WaitingLethalFx falls back cleanly after LethalFxWaitTimeoutMs if kind=7 never arrives");

        // ShouldExit prioritizes completedState outcome:Win over bare CLOSED when both arrive together
        Need(tr.ShouldExit(Guid.Empty, true, null, snapRev25, out var closedWithComp) && closedWithComp == "outcome:Win" &&
             tr.ShouldExit(Guid.Empty, true, null, null, out var bareClosed) && bareClosed == "closed",
             "v29 ShouldExit preserves outcome:Win from completedState even when CLOSED arrives in same frame");
    }

    // v30: Full combat impact fx kinds (8..13: CameraShake, CameraFocus, ScreenDarker, Sfx, SpecialVfx, SimpleAnim) & zero-delay HasNativeFx Move/Hit
    {
        const string snapV30Fx =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":false,"story":false,"turn":-1,"control":0,"outcome":null,"cast":[7,-1,40202,43,40],"fx":[[20,8,250,150],[21,9,1,240,800],[22,10,1,200],[23,11,"hit_heavy_01",100,1],[24,12,43,40],[25,13,1000019,1,180]],"actors":[[100401,100401,0,0,41,40,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,42,40,142,142,560,590,0,0,0,0,0,1],[1000019,30008,1,1,43,40,55,110,10,10,0,0,0,0,0,1]]}""";
        Need(MirrorSnapshot.TryParse(snapV30Fx, out var v30Snap, out _) &&
             System.Text.Encoding.UTF8.GetByteCount(snapV30Fx) < 2000 &&
             v30Snap.FxEvents.Count == 6 &&
             v30Snap.FxEvents[0].Kind == MirrorFxKind.CameraShake && Math.Abs(v30Snap.FxEvents[0].ShakeDuration - 0.25f) < 0.001f && Math.Abs(v30Snap.FxEvents[0].ShakeStrength - 1.5f) < 0.001f &&
             v30Snap.FxEvents[1].Kind == MirrorFxKind.CameraFocus && v30Snap.FxEvents[1].IsCameraFocus && Math.Abs(v30Snap.FxEvents[1].FocusSize - 2.4f) < 0.001f && Math.Abs(v30Snap.FxEvents[1].FocusSpeed - 8.0f) < 0.001f &&
             v30Snap.FxEvents[2].Kind == MirrorFxKind.ScreenDarker && v30Snap.FxEvents[2].ShowScreenDarker && Math.Abs(v30Snap.FxEvents[2].ScreenDarkerTime - 0.2f) < 0.001f &&
             v30Snap.FxEvents[3].Kind == MirrorFxKind.Sfx && v30Snap.FxEvents[3].Text == "hit_heavy_01" && v30Snap.FxEvents[3].SfxOneShot && !v30Snap.FxEvents[3].SfxStopAll && Math.Abs(v30Snap.FxEvents[3].SfxVolume - 1.0f) < 0.001f &&
             v30Snap.FxEvents[4].Kind == MirrorFxKind.SpecialVfx && v30Snap.FxEvents[4].X == 43 && v30Snap.FxEvents[4].Y == 40 &&
             v30Snap.FxEvents[5].Kind == MirrorFxKind.SimpleAnim && v30Snap.FxEvents[5].ActorId == 1000019 && v30Snap.FxEvents[5].SimpleAnimType == 1 && Math.Abs(v30Snap.FxEvents[5].SimpleAnimDuration - 0.18f) < 0.001f,
             "v30 MirrorSnapshot parses all 6 combat impact fx kinds (CameraShake, CameraFocus, ScreenDarker, Sfx, SpecialVfx, SimpleAnim)");

        var v30Tracker = new MirrorStateTracker();
        v30Tracker.Begin(Guid.NewGuid(), initSnap, snapEnter);
        var v30Diff1 = v30Tracker.Apply(v30Snap, snapV30Fx);
        var v30Diff2 = v30Tracker.Apply(v30Snap, snapV30Fx + " ");
        Need(v30Diff1 != null && v30Diff1.FxEvents.Count == 6 && v30Tracker.HasNativeFx &&
             v30Diff2 != null && v30Diff2.FxEvents.Count == 0,
             "v30 MirrorStateTracker deduplicates combat impact fx strictly by monotonic fxSeq");

        // Zero-delay Move/Hit pacing when HasNativeFx == true so Guest turn unlock never stalls
        var fastPq = new MirrorPresentationQueue();
        var fastDiff = new MirrorDiff { Cast = new MirrorCastEvent(7, -1, 40202, 43, 40), TurnChanged = true, NewTurn = -1 };
        fastDiff.Moved.Add(new MirrorActorState(-1, 100401, 0, false, 42, 40, 142, 142, 560, 590, true));
        fastDiff.StatsChanged.Add(new MirrorActorState(1000019, 30008, 1, true, 43, 40, 55, 110, 10, 10, true));
        fastPq.EnqueueDiff(fastDiff, id => id == -1 ? (40, 40) : ((int, int)?)null, hasNativeFx: true);
        Need(fastPq.TryDequeueReady(1000, out var fm) && fm.Kind == MirrorPresentationStepKind.Move && fm.DurationMs == 0 &&
             fastPq.TryDequeueReady(1000, out var fh) && fh.Kind == MirrorPresentationStepKind.Hit && fh.DurationMs == 0 &&
             fastPq.TryDequeueReady(1000, out var ft) && ft.Kind == MirrorPresentationStepKind.TurnFocus &&
             !fastPq.IsBusy(1000),
             "v30 MirrorPresentationQueue drains Move/Hit/TurnFocus with 0ms stall under HasNativeFx for instant Guest responsiveness");
    }

    // v31: Duplicate skill-effect SFX suppression & native bottom-left combat log relay (kind=14)
    {
        Need(MirrorFxEvent.IsSuppressedSfxClip("Effect/skill108.ogg") &&
             MirrorFxEvent.IsSuppressedSfxClip("effect/skill_slash") &&
             MirrorFxEvent.IsSuppressedSfxClip("UI_Click") &&
             MirrorFxEvent.IsSuppressedSfxClip("ButtonHover") &&
             !MirrorFxEvent.IsSuppressedSfxClip("hit_heavy_01") &&
             !MirrorFxEvent.IsSuppressedSfxClip("battle_parry"),
             "v31 IsSuppressedSfxClip suppresses prefab Effect/skill* and UI clicks while preserving standalone combat SFX");

        const string snapV31Log =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":false,"story":false,"turn":-1,"control":0,"outcome":"Win","fx":[[30,14,"Guest has used Scoundrel Fist"],[31,14,"Wild Boar takes 221 points of damage"],[32,14,"Wild Boar is defeated"],[33,14,"Guest's team wins the battle"]],"actors":[[100401,100401,0,0,41,40,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,42,40,142,142,560,590,0,0,0,0,0,1],[1000019,30008,1,1,43,40,0,110,10,10,0,0,0,0,0,0]]}""";
        Need(MirrorSnapshot.TryParse(snapV31Log, out var v31Snap, out _) &&
             System.Text.Encoding.UTF8.GetByteCount(snapV31Log) < 2000 &&
             v31Snap.FxEvents.Count == 4 &&
             v31Snap.FxEvents[0].Kind == MirrorFxKind.Log && v31Snap.FxEvents[0].Text == "Guest has used Scoundrel Fist" &&
             v31Snap.FxEvents[3].Kind == MirrorFxKind.Log && v31Snap.FxEvents[3].Text == "Guest's team wins the battle",
             "v31 MirrorSnapshot parses kind=14 native combat log lines cleanly under wire budget");

        var v31Tracker = new MirrorStateTracker();
        v31Tracker.Begin(Guid.NewGuid(), initSnap, snapEnter);
        var v31Diff1 = v31Tracker.Apply(v31Snap, snapV31Log);
        var v31Diff2 = v31Tracker.Apply(v31Snap, snapV31Log + " ");
        Need(v31Diff1 != null && v31Diff1.FxEvents.Count == 4 &&
             v31Diff2 != null && v31Diff2.FxEvents.Count == 0,
             "v31 MirrorStateTracker deduplicates kind=14 combat log lines strictly by monotonic fxSeq");
    }

    // v32: Toast notification filter (no damage/cast spam), r4 Morals/Courage round-trip, and MirrorOptimisticMove reconciliation
    {
        Need(MirrorFxEvent.IsToastNotificationLog("Vinegar Shrimp's Scoundrel Fist gained 6 EXP") &&
             MirrorFxEvent.IsToastNotificationLog("Courage increased by 2 points") &&
             MirrorFxEvent.IsToastNotificationLog("Vinegar Shrimp's Spirit increases by 10") &&
             MirrorFxEvent.IsToastNotificationLog("Wild Boar is defeated") &&
             !MirrorFxEvent.IsToastNotificationLog("Guest has used Scoundrel Fist") &&
             !MirrorFxEvent.IsToastNotificationLog("Wild Boar takes 221 points of damage") &&
             !MirrorFxEvent.IsToastNotificationLog("Wild Boar dodged the attack") &&
             !MirrorFxEvent.IsToastNotificationLog("野猪受到221点伤害"),
             "v32 IsToastNotificationLog keeps progression/Courage/EXP/status toasts and filters raw cast/damage spam");

        var moralEnc = Guid.NewGuid();
        var r4Morals = new MirrorRewardPayload
        {
            Encounter = moralEnc, RoamingMap = 1400, BattleExp = 160, LivingExp = 12,
            Morals = new[] { "BattleWinCourage" },
            GuestHp = 120, GuestEp = 540
        };
        string r4MoralsJson = r4Morals.Serialize();
        Need(MirrorRewardPayload.TryParse(r4MoralsJson, out var parsedMorals, out var mErr) && mErr == null &&
             parsedMorals.Morals.Count == 1 && parsedMorals.Morals[0] == "BattleWinCourage" &&
             !MirrorRewardPayload.TryParse($$"""{"e":"{{moralEnc:N}}","rmap":1400,"morals":[""]}""", out _, out _),
             "v32 r4 payload round-trips combat-earned Morals/Courage presets and rejects invalid entries");

        var opt = new MirrorOptimisticMove();
        opt.Begin(42, 40, 1000);
        Need(opt.Active && !opt.ShouldSkipConfirmMove(100401, 42, 40, 1100) && opt.Active &&
             opt.ShouldSkipConfirmMove(-1, 42, 40, 1150) && !opt.Active,
             "v32 MirrorOptimisticMove skips duplicate walk on matching -1 confirmation without affecting other actors");
        opt.Begin(42, 40, 2000);
        Need(!opt.ShouldSkipConfirmMove(-1, 41, 40, 2100) && !opt.Active,
             "v32 MirrorOptimisticMove reconciles cleanly if Authority confirms a different tile");
        opt.Begin(42, 40, 3000, ttlMs: 500);
        Need(!opt.ShouldSkipConfirmMove(-1, 42, 40, 3600) && !opt.Active,
             "v32 MirrorOptimisticMove expires stale prediction after TTL");
    }

    // v33: Ticket BoardDigest invariant across fx expiration (zero ticket churn), Confirmed->NextActivation recovery, and Basic Attack mapping
    {
        const string rev28Fx =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":false,"story":false,"turn":-1,"control":1,"outcome":null,"cast":[5,1000014,30008,33,42],"fx":[[10,4,1000014,"Attack1",2],[11,3,"109",33,42,2,1]],"actors":[[100401,100401,0,0,34,42,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,33,42,118,142,560,590,0,0,0,0,0,1],[1000014,30008,1,1,32,42,95,110,10,10,0,0,0,0,0,1]]}""";
        const string rev34NoFx =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":false,"story":false,"turn":-1,"control":1,"outcome":null,"cast":null,"fx":null,"actors":[[100401,100401,0,0,34,42,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,33,42,118,142,560,590,0,0,0,0,0,1],[1000014,30008,1,1,32,42,95,110,10,10,0,0,0,0,0,1]]}""";
        const string rev35Moved =
            """{"v":1,"map":1001,"rmap":1400,"mode":1,"friendly":false,"story":false,"turn":-1,"control":1,"outcome":null,"cast":null,"fx":null,"actors":[[100401,100401,0,0,34,42,142,142,590,590,0,0,0,0,0,1],[-1,100401,0,0,33,41,118,142,560,590,0,0,0,0,0,1],[1000014,30008,1,1,32,42,95,110,10,10,0,0,0,0,0,1]]}""";
        string d28 = BoundTurnSample.BoardDigest(rev28Fx);
        string d34 = BoundTurnSample.BoardDigest(rev34NoFx);
        string d35 = BoundTurnSample.BoardDigest(rev35Moved);
        Need(d28.Length == 64 && d28 == d34 && d28 != d35,
             "v33 BoundTurnSample.BoardDigest stays identical when fx/cast age out (zero ticket churn) and changes on real board movement");

        // Basic / Normal Attack (e.g. 40000 barehand / weapon basic, 0 EP) resolves alongside kungfu skills
        var basicOffers = new[] { "wait", "attack:1000014:40000", "attack:1000014:40201" };
        Need(BattleChoices.ValidSet(string.Join(",", basicOffers)) &&
             MirrorInputMapper.ResolveAttack(1000014, 40000, basicOffers, out var basicCmd, out _) && basicCmd == "attack:1000014:40000" &&
             MirrorInputMapper.ResolveAttack(1000014, 40201, basicOffers, out var kfCmd, out _) && kfCmd == "attack:1000014:40201",
             "v33 Basic/Normal Attack (40000) and Kungfu skills coexist cleanly as explicit offered attack commands");

        // MirrorOptimisticMove expiry check triggers clean reconciliation
        var expOpt = new MirrorOptimisticMove();
        expOpt.Begin(33, 41, 1000, ttlMs: 400);
        Need(!expOpt.IsExpired(1399) && expOpt.IsExpired(1401),
             "v33 MirrorOptimisticMove.IsExpired detects unconfirmed move after TTL for position reconciliation");
    }

    // v34: Host private drop/EXP log filter, >16 repeated moves on one activation, StashItemPolicy, and Live Zero-Relog Stash sync
    {
        // 1. Host private drop & character EXP lines are blocked from fx kind=14 while skill EXP & shared morale/defeat remain
        Need(MirrorFxEvent.IsPrivateHostRewardLog("gained Wild boar skin x1") &&
             MirrorFxEvent.IsPrivateHostRewardLog("Vinegar Shrimp gained Wild boar skin x1") &&
             MirrorFxEvent.IsPrivateHostRewardLog("Vinegar Shrimp gained 28 EXP") &&
             MirrorFxEvent.IsPrivateHostRewardLog("获得野猪皮x1") &&
             !MirrorFxEvent.IsToastNotificationLog("gained Wild boar skin x1") &&
             !MirrorFxEvent.IsToastNotificationLog("Vinegar Shrimp gained 28 EXP") &&
             MirrorFxEvent.IsToastNotificationLog("Vinegar Shrimp's Scoundrel Fist gained 6 EXP") &&
             MirrorFxEvent.IsToastNotificationLog("Courage increased by 2 points") &&
             MirrorFxEvent.IsToastNotificationLog("Wild Boar is defeated"),
             "v34 IsToastNotificationLog blocks Host private item drops and character EXP from leaking into kind=14 while keeping skill EXP and combat morale");

        // 2. Repeated moves (>16, e.g. 20 moves inside activation=1) succeed cleanly over DefenceChannel without forced wait
        int repPort;
        using (var s = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) repPort = ((IPEndPoint)s.Client.LocalEndPoint).Port;
        var repTok = Guid.NewGuid().ToString("N");
        var repEnc = Guid.NewGuid();
        using var repHost = new DefenceChannel(true, "127.0.0.1", repPort, repTok);
        using var repJoin = new DefenceChannel(false, "127.0.0.1", repPort, repTok);
        int repDispatches = 0;
        for (int step = 1; step <= 20; step++)
        {
            string mv = $"move:{20 + (step % 4)}:{10 + (step / 4)}";
            string choices = $"wait,attack:1000019:40000,attack:1000019:40201,{mv}";
            var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"step-{step}")));
            var proof = new DefenceBinding(1, 2, 1, digest, true, true, choices);
            string dispatched = null;
            bool confirmed = false;
            var sw = Stopwatch.StartNew();
            while (repJoin.State != DefenceState.Offered && sw.ElapsedMilliseconds < 4000)
            {
                repHost.HostTick(repEnc, proof, (_, _) => true, (_, c) => { dispatched = c; confirmed = true; repDispatches++; }, (_, c) => confirmed && c == dispatched);
                repJoin.JoinTick(repEnc, null);
                Thread.Sleep(5);
            }
            Need(repJoin.State == DefenceState.Offered && repJoin.Options.Contains("attack:1000019:40000") && repJoin.Options.Contains("attack:1000019:40201") &&
                 repJoin.Request(repEnc, repJoin.Ticket, mv), $"v34 repeated-move step {step} offered with Basic+Kungfu and accepted");
            sw.Restart();
            while (repJoin.State != DefenceState.Confirmed && sw.ElapsedMilliseconds < 4000)
            {
                repHost.HostTick(repEnc, proof, (_, _) => true, (_, c) => { dispatched = c; confirmed = true; repDispatches++; }, (_, c) => confirmed && c == dispatched);
                repJoin.JoinTick(repEnc, null);
                Thread.Sleep(5);
            }
            Need(repJoin.State == DefenceState.Confirmed && repJoin.LastConfirmed == mv, $"v34 repeated-move step {step} confirmed");
        }
        Need(repDispatches == 20 && repHost.State != DefenceState.Held && repJoin.State != DefenceState.Held,
             "v34 20 consecutive moves in activation=1 complete cleanly without forced wait or Held state");

        // 3. StashItemPolicy fail-closed allow/block matrix
        Need(HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(23204, 1073741824L, 1, 100, false, false, false) && // Medicine (Revival Pill)
             HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(30101, 68719476736L, 3, 50, false, false, false) && // Hide (Wild boar skin)
             HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(40101, 16384L, 1, 500, false, false, false) &&      // KungfuBook_Outer_Fist
             HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(10001, 2L, 1, 250, false, false, false) &&          // Equip_Weapon_Sword
             HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(12005, 4096L, 1, 200, false, false, false) &&       // Equip_Armor
             HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(13001, 8192L, 1, 300, false, false, false) &&       // Equip_Amulet
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(90001, HerosAdventureCoop.Stash.StashItemPolicy.MiscQuestBit, 1, 100, false, false, false) &&
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(90002, HerosAdventureCoop.Stash.StashItemPolicy.MiscPropBit, 1, 100, false, false, false) &&
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(90003, HerosAdventureCoop.Stash.StashItemPolicy.ConsumeableSpecialBit, 1, 100, false, false, false) &&
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(90004, HerosAdventureCoop.Stash.StashItemPolicy.EquipPetMask, 1, 100, false, false, false) &&
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(23204, 1073741824L, 1, 0, false, false, false) &&  // Unsellable plot item (price=0)
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(23204, 1073741824L, 0, 100, false, false, false) &&// Zero count
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(10001, 2L, 1, 250, false, true, false) &&          // Currently equipped
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(10001, 2L, 1, 250, false, false, true) &&          // Forged/modified
             !HerosAdventureCoop.Stash.StashItemPolicy.IsAllowed(23204, 1073741824L, 1, 100, true, false, false),   // Forbidden
             "v34 StashItemPolicy allows consumables/materials/manuals/gear and blocks quest/prop/special/pet/unsellable/equipped/forged/forbidden fail-closed");

        // 4. Live zero-relog multi-item Stash loopback test (Host deposit -> Join sees immediately -> Join withdraws -> zero duplication)
        string stashDir = Path.Combine(Path.GetTempPath(), "hero-live-stash-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stashDir);
        try
        {
            int stashPort;
            using (var s = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) stashPort = ((IPEndPoint)s.Client.LocalEndPoint).Port;
            var stashCamp = Guid.NewGuid();
            var stashTok = Guid.NewGuid().ToString("N");
            var hostBag = new MockLiveStashBag(new Dictionary<int, int> { [30101] = 3, [23204] = 2 });
            var joinBag = new MockLiveStashBag(new Dictionary<int, int> { [10001] = 1 });
            using var hostStash = new HerosAdventureCoop.Stash.LiveStashRuntime(true, "127.0.0.1", stashPort, stashCamp, stashTok, stashDir, hostBag);
            using var joinStash = new HerosAdventureCoop.Stash.LiveStashRuntime(false, "127.0.0.1", stashPort, stashCamp, stashTok, stashDir, joinBag);
            void PumpStash(Func<bool> cond, string lbl)
            {
                var sw = Stopwatch.StartNew();
                while (!cond() && sw.ElapsedMilliseconds < 4000) { hostStash.Tick(); joinStash.Tick(); Thread.Sleep(5); }
                Need(cond(), lbl);
            }
            PumpStash(() => hostStash.Ready && joinStash.Ready, "v34 LiveStash Host & Join synchronize immediately with zero relog");
            Need(hostStash.RequestTransfer(30101, deposit: true, 2, out _) && hostBag.CountOf(30101) == 1 && hostStash.SharedCountOf(30101) == 2,
                 "v34 Host deposits Wild boar skin x2 with atomic debit-before-credit");
            PumpStash(() => joinStash.SharedCountOf(30101) == 2, "v34 Join sees Host's Wild boar skin x2 immediately with zero relog");
            Need(joinStash.RequestTransfer(30101, deposit: false, 1, out _), "v34 Join requests withdraw Wild boar skin x1");
            PumpStash(() => !joinStash.Pending && joinBag.CountOf(30101) == 1 && hostStash.SharedCountOf(30101) == 1 && joinStash.SharedCountOf(30101) == 1,
                 "v34 Join withdraws Wild boar skin x1 live with strict conservation (Host=1, Stash=1, Join=1)");
            Need(joinStash.RequestTransfer(10001, deposit: true, 1, out _) && joinBag.CountOf(10001) == 0,
                 "v34 Join deposits standard Sword (10001) with atomic debit-before-credit");
            PumpStash(() => !joinStash.Pending && hostStash.SharedCountOf(10001) == 1 && joinStash.SharedCountOf(10001) == 1,
                 "v34 Host sees Join's Sword immediately with zero relog");
            Need(hostStash.RequestTransfer(10001, deposit: false, 1, out _) && hostBag.CountOf(10001) == 1 && hostStash.SharedCountOf(10001) == 0,
                 "v34 Host withdraws Join's Sword immediately with zero duplication");
            PumpStash(() => joinStash.SharedCountOf(10001) == 0, "v34 Join sees Sword removed from shared stash immediately");
        }
        finally { try { Directory.Delete(stashDir, true); } catch { } }
    }

    // v35: Authority visual-mask guard for Mirror Battle & RoamingSmoothFollower continuous world-space interpolation + DiamondLink float round-trip
    {
        // 1. Authority visual masking NEVER fires on Mirror Battle (Guarded == true)
        Need(MirrorVisualMaskPolicy.ShouldMaskAuthorityMoveMarks(mirrorGuarded: false, isOwnedRemoteTurn: true) &&
             !MirrorVisualMaskPolicy.ShouldMaskAuthorityMoveMarks(mirrorGuarded: true, isOwnedRemoteTurn: true) &&
             !MirrorVisualMaskPolicy.ShouldMaskAuthorityMoveMarks(mirrorGuarded: false, isOwnedRemoteTurn: false) &&
             !MirrorVisualMaskPolicy.ShouldMaskAuthorityMoveMarks(mirrorGuarded: true, isOwnedRemoteTurn: false),
             "v35 MirrorVisualMaskPolicy masks remote move tiles only on Authority and never when MirrorBattleController.Guarded is true");

        // 2. RoamingSmoothFollower continuous multi-tile glide without zero-velocity stops, stop hysteresis, and teleport/map snap
        var f = new RoamingSmoothFollower();
        Need(f.OnSample(1400, 10.00f, 5.00f, 0f, peerMoving: false, nowSec: 1.0f) &&
             MathF.Abs(f.CurrentX - 10.00f) < 0.001f && !f.IsMoving,
             "v35 RoamingSmoothFollower snaps cleanly on initial spawn");

        float tSec = 1.0f;
        float prevX = f.CurrentX;
        bool stayedMovingEveryFrame = true;
        bool advancedMonotonically = true;
        // Simulate walking smoothly across 3 tiles (10.0 -> 13.0) with ~35ms peer packets & 16ms render frames
        for (int frame = 1; frame <= 60; frame++)
        {
            tSec += 0.016f;
            if (frame % 2 == 1)
            {
                float targetX = 10.0f + (frame / 60f) * 3.0f;
                float targetY = 5.0f + (frame / 60f) * 1.5f;
                f.OnSample(1400, targetX, targetY, 0f, peerMoving: true, nowSec: tSec);
            }
            f.Step(0.016f, tSec);
            if (!f.IsMoving) stayedMovingEveryFrame = false;
            if (f.CurrentX <= prevX) advancedMonotonically = false;
            prevX = f.CurrentX;
        }
        Need(stayedMovingEveryFrame && advancedMonotonically && f.CurrentX > 12.2f && f.CurrentX <= 13.05f,
             "v35 RoamingSmoothFollower glides continuously across multi-tile path with IsMoving==true and zero inter-tile pauses");

        // Stop walking: stays moving briefly during arrival/hysteresis, then transitions cleanly to idle
        f.OnSample(1400, 13.0f, 6.5f, 0f, peerMoving: false, nowSec: tSec);
        for (int frame = 0; frame < 60; frame++)
        {
            tSec += 0.016f;
            f.Step(0.016f, tSec);
        }
        Need(!f.IsMoving && MathF.Abs(f.CurrentX - 13.0f) < 0.02f && MathF.Abs(f.CurrentY - 6.5f) < 0.02f,
             "v35 RoamingSmoothFollower settles cleanly to idle after stop hysteresis");

        // Teleport snap (> 4.5 world units) and map-change snap
        Need(f.OnSample(1400, 30.0f, 20.0f, 0f, peerMoving: false, nowSec: tSec + 0.05f) &&
             MathF.Abs(f.CurrentX - 30.0f) < 0.001f && !f.IsMoving,
             "v35 RoamingSmoothFollower snaps immediately on large teleport (> 4.5 units)");
        Need(f.OnSample(1301, 2.5f, 3.25f, 0f, peerMoving: false, nowSec: tSec + 0.10f) &&
             f.MapId == 1301 && MathF.Abs(f.CurrentX - 2.5f) < 0.001f && MathF.Abs(f.CurrentY - 3.25f) < 0.001f,
             "v35 RoamingSmoothFollower snaps immediately on map change");

        // 3. Quantized float GridPosition + DiamondLink loopback round-trip (both directions, including proactive Host push)
        int roamPort;
        using (var s = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) roamPort = ((IPEndPoint)s.Client.LocalEndPoint).Port;
        var roamTok = Guid.NewGuid().ToString("N");
        using var roamHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", roamPort, roamTok);
        using var roamJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", roamPort, roamTok);
        roamHost.Publish(1400, 26, 14, 0, 12.34f, -5.67f, 0.0f, moving: true);
        roamJoin.Publish(1400, 25, 14, 0, 11.88f, -5.42f, 0.0f, moving: true);
        var rSw = Stopwatch.StartNew();
        HerosAdventureCoop.Net.GridPosition seenByJoin = default, seenByHost = default;
        bool joinGot = false, hostGot = false;
        while ((!joinGot || !hostGot) && rSw.ElapsedMilliseconds < 4000)
        {
            if (!joinGot) joinGot = roamJoin.TryGetRemote(1400, out seenByJoin);
            if (!hostGot) hostGot = roamHost.TryGetRemote(1400, out seenByHost);
            Thread.Sleep(10);
        }
        Need(joinGot && hostGot &&
             seenByJoin.HasWorld && seenByJoin.IsMoving &&
             MathF.Abs(RoamingSmoothFollower.Dequantize(seenByJoin.Wx!.Value) - 12.34f) < 0.005f &&
             MathF.Abs(RoamingSmoothFollower.Dequantize(seenByJoin.Wy!.Value) - (-5.67f)) < 0.005f &&
             seenByHost.HasWorld && seenByHost.IsMoving &&
             MathF.Abs(RoamingSmoothFollower.Dequantize(seenByHost.Wx!.Value) - 11.88f) < 0.005f &&
             MathF.Abs(RoamingSmoothFollower.Dequantize(seenByHost.Wy!.Value) - (-5.42f)) < 0.005f,
             "v35 DiamondLink round-trips quantized float world coordinates (0.01f precision) and Moving flag bidirectionally under UDP limit");
    }

    // v36: 3-state locomotion (Idle/Walk/Run), zero walk-in-place even on stale Moving=2, and DiamondLink Moving=0/1/2 round-trip
    {
        // 1. Sender classifier returns Idle when stationary >= 80ms even if nativeIsRun is true
        Need(RoamingSmoothFollower.ClassifySenderLocomotion(0.0f, 0.10f, nativeIsRun: true) == RoamingLocomotion.Idle &&
             RoamingSmoothFollower.ClassifySenderLocomotion(0.05f, 0.08f, nativeIsRun: false) == RoamingLocomotion.Idle &&
             RoamingSmoothFollower.ClassifySenderLocomotion(1.8f, 0.0f, nativeIsRun: false) == RoamingLocomotion.Walk &&
             RoamingSmoothFollower.ClassifySenderLocomotion(1.8f, 0.0f, nativeIsRun: true) == RoamingLocomotion.Run &&
             RoamingSmoothFollower.ClassifySenderLocomotion(3.6f, 0.0f, nativeIsRun: false) == RoamingLocomotion.Run,
             "v36 ClassifySenderLocomotion emits Idle when stationary >=80ms and cleanly separates Walk vs Run");

        // 2. Idle -> Walk -> Run -> Idle with zero drop mid-run and ZERO walk-in-place even when stale Moving=2 packets keep arriving
        var rf = new RoamingSmoothFollower();
        float now = 1.0f;
        rf.OnSample(1400, 5.0f, 5.0f, 0f, RoamingLocomotion.Idle, now);
        rf.Step(0.016f, now);
        Need(rf.Locomotion == RoamingLocomotion.Idle && !rf.IsMoving, "v36 starts in Idle");

        // Walk phase
        bool allWalk = true;
        for (int i = 1; i <= 20; i++)
        {
            now += 0.016f;
            if (i % 2 == 1) rf.OnSample(1400, 5.0f + i * 0.05f, 5.0f, 0f, RoamingLocomotion.Walk, now);
            rf.Step(0.016f, now);
            if (rf.Locomotion != RoamingLocomotion.Walk) allWalk = false;
        }
        Need(allWalk, "v36 stays smoothly in Walk across continuous walk packets");

        // Run phase
        bool allRun = true;
        for (int i = 1; i <= 25; i++)
        {
            now += 0.016f;
            if (i % 2 == 1) rf.OnSample(1400, 6.0f + i * 0.10f, 5.0f, 0f, RoamingLocomotion.Run, now);
            rf.Step(0.016f, now);
            if (rf.Locomotion != RoamingLocomotion.Run) allRun = false;
        }
        Need(allRun, "v36 transitions cleanly to Run and stays in Run across multi-tile sprint");

        // Stop moving while sender maliciously/stalely keeps sending Moving = Run (2) at the same position!
        float stopX = rf.TargetX;
        for (int i = 1; i <= 40; i++)
        {
            now += 0.016f;
            if (i % 3 == 0) rf.OnSample(1400, stopX, 5.0f, 0f, RoamingLocomotion.Run, now);
            rf.Step(0.016f, now);
        }
        Need(rf.Locomotion == RoamingLocomotion.Idle && !rf.IsMoving && MathF.Abs(rf.CurrentX - stopX) < 0.02f,
             "v36 ALWAYS returns to Idle when stationary even if stale Moving=2 packets continue arriving (zero walk-in-place)");

        // 3. DiamondLink loopback round-trip preserves Locomotion = 0 / 1 / 2
        int lPort;
        using (var s = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) lPort = ((IPEndPoint)s.Client.LocalEndPoint).Port;
        var lTok = Guid.NewGuid().ToString("N");
        using var lHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", lPort, lTok);
        using var lJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", lPort, lTok);
        foreach (byte mode in new byte[] { 2, 1, 0 })
        {
            lHost.Publish(1400, 26, 14, 0, 14.20f + mode * 0.5f, -3.10f, 0f, mode);
            lJoin.Publish(1400, 25, 14, 0, 13.10f + mode * 0.5f, -3.10f, 0f, mode);
            var lSw = Stopwatch.StartNew();
            HerosAdventureCoop.Net.GridPosition jGot = default, hGot = default;
            bool ok = false;
            while (!ok && lSw.ElapsedMilliseconds < 4000)
            {
                if (lJoin.TryGetRemote(1400, out jGot) && lHost.TryGetRemote(1400, out hGot) &&
                    jGot.Locomotion == mode && hGot.Locomotion == mode)
                    ok = true;
                else
                    Thread.Sleep(10);
            }
            Need(ok, $"v36 DiamondLink round-trips Locomotion={mode} cleanly in both directions");
        }
    }

    // v37: Generalized CoopMapPolicy, CoopRewardItemPolicy, multi-map MirrorStateTracker, and cross-map hide + snap
    {
        // 1. CoopMapPolicy matrix
        Need(CoopMapPolicy.IsStandardRoamingMap(1400, isWorldMap: false) &&
             CoopMapPolicy.IsStandardRoamingMap(2001, isWorldMap: false) &&
             CoopMapPolicy.IsStandardRoamingMap(5006, isWorldMap: false) &&
             !CoopMapPolicy.IsStandardRoamingMap(100, isWorldMap: true) &&
             !CoopMapPolicy.IsStandardRoamingMap(0, isWorldMap: false) &&
             !CoopMapPolicy.IsStandardRoamingMap(-5, isWorldMap: false) &&
             !CoopMapPolicy.IsStandardRoamingMap(10190, isWorldMap: false),
             "v37 CoopMapPolicy allows all standard roaming maps and rejects World Map, invalid, and placeholder 10190");

        Need(CoopMapPolicy.IsRoamingPresenceAllowed(2001, false, true, false) &&
             !CoopMapPolicy.IsRoamingPresenceAllowed(2001, true, true, false) &&
             !CoopMapPolicy.IsRoamingPresenceAllowed(2001, false, false, false) &&
             !CoopMapPolicy.IsRoamingPresenceAllowed(2001, false, true, true) &&
             CoopMapPolicy.IsLiveStashAllowed(5006, false, true, false) &&
             !CoopMapPolicy.IsLiveStashAllowed(5006, true, true, false),
             "v37 CoopMapPolicy gates roaming presence and Live Stash cleanly against World Map, loading, and non-roaming states");

        Need(CoopMapPolicy.IsCoopBattleAllowed(2001, false, false, 1) &&
             !CoopMapPolicy.IsCoopBattleAllowed(2001, true, false, 1) &&
             !CoopMapPolicy.IsCoopBattleAllowed(2001, false, true, 1) &&
             !CoopMapPolicy.IsCoopBattleAllowed(2001, false, false, 2),
             "v37 CoopMapPolicy allows non-story non-duel battles on any standard roaming map and blocks World Map, story, and duels");

        // 2. CoopRewardItemPolicy fail-closed loot filter
        Need(CoopRewardItemPolicy.IsAllowedLootItem(23204, CoopRewardItemPolicy.ConsumeableEdibleMask, 2, 100) &&
             CoopRewardItemPolicy.IsAllowedLootItem(30101, CoopRewardItemPolicy.ConsumeableMaterialMask, 1, 50) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(90001, CoopRewardItemPolicy.MiscQuestBit, 1, 100) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(90002, CoopRewardItemPolicy.MiscPropBit, 1, 100) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(90003, CoopRewardItemPolicy.MiscMapMask, 1, 100) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(90004, CoopRewardItemPolicy.ConsumeableSpecialBit, 1, 100) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(90005, CoopRewardItemPolicy.ConsumableChestMask, 1, 100) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(90006, CoopRewardItemPolicy.EquipPetMask, 1, 100) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(23204, CoopRewardItemPolicy.ConsumeableEdibleMask, 1, 0) &&
             !CoopRewardItemPolicy.IsAllowedLootItem(23204, CoopRewardItemPolicy.ConsumeableEdibleMask, 1, 100, isForbidden: true),
             "v37 CoopRewardItemPolicy allows normal loot and blocks quest/prop/map/special/chest/pet/unsellable/forbidden items");

        // 3. Multi-map MirrorStateTracker.ShouldEnter & CheckRoamingMapReady
        var v37Enc = Guid.NewGuid();
        const string cityBanditSnap =
            """{"v":1,"map":2050,"rmap":2001,"mode":1,"friendly":true,"story":false,"turn":100401,"control":1,"outcome":null,"actors":[[100401,100401,0,0,5,0,138,138,590,590,0,0,0,0,0,1],[900201,31001,1,1,8,3,120,120,20,20,0,0,0,0,0,1]]}""";
        Need(MirrorStateTracker.ShouldEnter(v37Enc, true, true, 2001, false, false, cityBanditSnap, out var citySnap, out var cityErr) &&
             cityErr == null && citySnap != null &&
             !MirrorStateTracker.ShouldEnter(v37Enc, true, true, 1400, false, false, cityBanditSnap, out _, out var mismatchErr) &&
             mismatchErr.Contains("2001", StringComparison.Ordinal) &&
             !MirrorStateTracker.ShouldEnter(v37Enc, true, true, 0, false, false, cityBanditSnap, out _, out _) &&
             MirrorRewardPolicy.CheckRoamingMapReady(2001, 2001) == MirrorRewardSyncOutcome.Applied &&
             MirrorRewardPolicy.CheckRoamingMapReady(1400, 2001) == MirrorRewardSyncOutcome.Skipped &&
             MirrorRewardPolicy.CheckRoamingMapReady(0, 2001) == MirrorRewardSyncOutcome.Deferred,
             "v37 MirrorStateTracker and MirrorRewardPolicy work on any matching standard roaming map and fail closed on cross-map mismatch");

        // 4. Cross-map DiamondLink hide + immediate snap on map transition
        int cmPort;
        using (var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            cmPort = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
        string cmTok = Guid.NewGuid().ToString("N");
        using var cmHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", cmPort, cmTok);
        using var cmJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", cmPort, cmTok);
        cmHost.Publish(2001, 10, 12, 0, 10.0f, 12.0f, 0f, (byte)RoamingLocomotion.Run);
        cmJoin.Publish(1400, 5, 6, 0, 5.0f, 6.0f, 0f, (byte)RoamingLocomotion.Idle);
        System.Threading.Thread.Sleep(250);
        Need(!cmJoin.TryGetRemote(1400, out _) && !cmHost.TryGetRemote(2001, out _),
             "v37 cross-map peers stay hidden when on different standard roaming maps (1400 vs 2001)");
        cmJoin.Publish(2001, 11, 12, 0, 11.0f, 12.0f, 0f, (byte)RoamingLocomotion.Walk);
        var cmSw = System.Diagnostics.Stopwatch.StartNew();
        HerosAdventureCoop.Net.GridPosition seenHost = default;
        bool metOn2001 = false;
        while (!metOn2001 && cmSw.ElapsedMilliseconds < 4000)
        {
            if (cmJoin.TryGetRemote(2001, out seenHost)) metOn2001 = true;
            else System.Threading.Thread.Sleep(10);
        }
        var cmFollower = new RoamingSmoothFollower();
        cmFollower.OnSample(1400, 5.0f, 6.0f, 0f, RoamingLocomotion.Idle, 1.0f);
        float targetWx = seenHost.Wx.GetValueOrDefault() / 100f;
        float targetWy = seenHost.Wy.GetValueOrDefault() / 100f;
        float targetWz = seenHost.Wz.GetValueOrDefault() / 100f;
        bool snappedOnMapChange = cmFollower.OnSample(2001, targetWx, targetWy, targetWz, (RoamingLocomotion)seenHost.Locomotion, 1.1f);
        Need(metOn2001 && seenHost.Map == 2001 && seenHost.HasWorld && snappedOnMapChange &&
             MathF.Abs(cmFollower.CurrentX - targetWx) < 0.001f &&
             MathF.Abs(cmFollower.CurrentY - targetWy) < 0.001f,
             "v37 peers re-sync cleanly upon entering the same standard roaming map (2001) with immediate follower snap");
    }

    // v38: Cross-map teleport (1400 -> 1500) & ClearLocal immediately hide remote avatar on BOTH peers,
    // and rejoining on 1500 snaps cleanly without cloning or stale 1400 coords.
    {
        int tpPort;
        using (var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            tpPort = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
        string tpTok = Guid.NewGuid().ToString("N");
        using var tpHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", tpPort, tpTok);
        using var tpJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", tpPort, tpTok);

        // Both start on map 1400 and see each other
        tpHost.Publish(1400, 10, 10, 0, 10.0f, 10.0f, 0f, (byte)RoamingLocomotion.Idle);
        tpJoin.Publish(1400, 12, 10, 0, 12.0f, 10.0f, 0f, (byte)RoamingLocomotion.Idle);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool bothOn1400 = false;
        while (!bothOn1400 && sw.ElapsedMilliseconds < 4000)
        {
            if (tpHost.TryGetRemote(1400, out _) && tpJoin.TryGetRemote(1400, out _)) bothOn1400 = true;
            else System.Threading.Thread.Sleep(10);
        }
        Need(bothOn1400, "v38 baseline: Host and Join both visible on map 1400");

        // Host begins teleporting (ClearLocal -> map 1500) while Join remains on 1400
        tpHost.ClearLocal();
        Need(!tpHost.TryGetRemote(1400, out _), "v38 Host ClearLocal immediately clears local cached remote");
        sw.Restart();
        bool joinHidOnClear = false;
        while (!joinHidOnClear && sw.ElapsedMilliseconds < 800)
        {
            if (!tpJoin.TryGetRemote(1400, out _)) joinHidOnClear = true;
            else System.Threading.Thread.Sleep(10);
        }
        Need(joinHidOnClear, "v38 Host ClearLocal proactively hides Host avatar on Join (<800ms, no 3s frozen clone)");

        // Host arrives on map 1500 while Join is still on map 1400
        tpHost.Publish(1500, 40, 50, 0, 40.5f, 50.25f, 0f, (byte)RoamingLocomotion.Idle);
        System.Threading.Thread.Sleep(200);
        Need(!tpHost.TryGetRemote(1500, out _) && !tpJoin.TryGetRemote(1400, out _),
             "v38 cross-map teleport (Host=1500, Join=1400) keeps remote hidden on BOTH peers");

        // Join teleports to map 1500 -> both immediately sync on 1500 and follower snaps cleanly
        tpJoin.Publish(1500, 41, 50, 0, 41.0f, 50.0f, 0f, (byte)RoamingLocomotion.Walk);
        sw.Restart();
        HerosAdventureCoop.Net.GridPosition seenHost1500 = default, seenJoin1500 = default;
        bool bothOn1500 = false;
        while (!bothOn1500 && sw.ElapsedMilliseconds < 4000)
        {
            if (tpJoin.TryGetRemote(1500, out seenHost1500) && tpHost.TryGetRemote(1500, out seenJoin1500))
                bothOn1500 = true;
            else System.Threading.Thread.Sleep(10);
        }
        var f1500 = new RoamingSmoothFollower();
        f1500.OnSample(1400, 10.0f, 10.0f, 0f, RoamingLocomotion.Idle, 1.0f);
        float wx1500 = seenHost1500.Wx.GetValueOrDefault() / 100f;
        float wy1500 = seenHost1500.Wy.GetValueOrDefault() / 100f;
        bool snapped1500 = f1500.OnSample(1500, wx1500, wy1500, 0f, (RoamingLocomotion)seenHost1500.Locomotion, 1.2f);
        Need(bothOn1500 && seenHost1500.Map == 1500 && seenJoin1500.Map == 1500 && snapped1500 &&
             MathF.Abs(f1500.CurrentX - 40.5f) < 0.02f && MathF.Abs(f1500.CurrentY - 50.25f) < 0.02f,
             "v38 rejoining on map 1500 syncs both peers and snaps follower cleanly with zero stale 1400 coords");
    }

    // v40: Strict same-map battle join gate, high-Move-Range PackOffer wire cap, DefenceChannel timeout recovery,
    // CoopMapMarkerPolicy, and DiamondLink.TryGetRemoteAnyMap cross-map visibility
    {
        // 1. Strict same-map battle join gate
        Need(CoopMapPolicy.CanStartCoopEncounter(2074, false, 2074, true, 1, false) &&
             !CoopMapPolicy.CanStartCoopEncounter(2074, false, 1400, true, 1, false) &&
             !CoopMapPolicy.CanStartCoopEncounter(2074, false, 2074, false, 1, false) &&
             !CoopMapPolicy.CanStartCoopEncounter(2074, false, null, true, 1, false) &&
             !CoopMapPolicy.CanStartCoopEncounter(1, true, 1, true, 1, false) &&
             !CoopMapPolicy.CanStartCoopEncounter(2074, false, 2074, true, 2, false) &&
             !CoopMapPolicy.CanStartCoopEncounter(2074, false, 2074, true, 1, true),
             "v40 CoopMapPolicy.CanStartCoopEncounter strictly requires fresh peer on exact same standard roaming map");

        Need(CoopMapPolicy.CanAcceptBattleInvite(2074, false, false, 2074) &&
             !CoopMapPolicy.CanAcceptBattleInvite(1400, false, false, 2074) &&
             !CoopMapPolicy.CanAcceptBattleInvite(2074, true, false, 2074) &&
             !CoopMapPolicy.CanAcceptBattleInvite(2074, false, true, 2074) &&
             !CoopMapPolicy.CanAcceptBattleInvite(0, false, false, 2074),
             "v40 CoopMapPolicy.CanAcceptBattleInvite strictly rejects cross-map, WorldMap, and loading invites");

        // 2. PackOffer with Move Range = 30 (120 move tiles + 4 attacks + wait) stays under 700 chars & preserves wait + all attacks
        var bigAttacks = new[] { "attack:1000019:40000", "attack:1000019:40201", "attack:1000020:40000", "attack:1000020:40202" };
        var bigMoves = new List<string>();
        for (int i = 0; i < 120; i++) bigMoves.Add($"move:{10 + (i % 15)}:{10 + (i / 15)}");
        string packed = BattleChoices.PackOffer(true, bigAttacks, bigMoves, 64, 700);
        var packedItems = packed.Split(',');
        Need(packed.Length <= 700 && packedItems.Length <= 64 && BattleChoices.ValidSet(packed) &&
             packedItems[0] == "wait" &&
             bigAttacks.All(a => BattleChoices.Contains(packed, a)) &&
             packedItems.Count(x => x.StartsWith("move:", StringComparison.Ordinal)) >= 40,
             "v40 BattleChoices.PackOffer caps Move Range=30 offers <=700 chars while preserving wait and all attack choices");

        // 3. DefenceChannel.RecoverTimeout() recovers cleanly from stuck Applying state
        int recPort;
        using (var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            recPort = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
        string recTok = Guid.NewGuid().ToString("N");
        var recEnc = Guid.NewGuid();
        using var recAuth = new DefenceChannel(true, "127.0.0.1", recPort, recTok);
        using var recGuest = new DefenceChannel(false, "127.0.0.1", recPort, recTok);
        var recProof = new DefenceBinding(1, 2, 1, new string('F', 64), true, true, "wait,attack:1000019:40000");
        bool neverConfirm = true;
        string recLastDispatched = null;
        void RecStep()
        {
            recAuth.HostTick(recEnc, recProof, (_, _) => true, (_, c) => recLastDispatched = c, (_, _) => !neverConfirm);
            recGuest.JoinTick(recEnc, null);
        }
        var recSw = System.Diagnostics.Stopwatch.StartNew();
        while (recGuest.State != DefenceState.Offered && recSw.ElapsedMilliseconds < 4000) { RecStep(); System.Threading.Thread.Sleep(10); }
        Need(recGuest.State == DefenceState.Offered && recGuest.Request(recEnc, recGuest.Ticket, "wait"),
             "v40 timeout test: Guest requests wait");
        recSw.Restart();
        while (recAuth.State != DefenceState.Applying && recSw.ElapsedMilliseconds < 4000) { RecStep(); System.Threading.Thread.Sleep(10); }
        Need(recAuth.State == DefenceState.Applying && recLastDispatched == "wait",
             "v40 timeout test: Authority enters Applying without confirm");
        recAuth.RecoverTimeout();
        Need(recAuth.State == DefenceState.Inactive, "v40 DefenceChannel.RecoverTimeout resets Applying -> Inactive");
        neverConfirm = false;
        recSw.Restart();
        while (recGuest.State != DefenceState.Offered && recSw.ElapsedMilliseconds < 4000) { RecStep(); System.Threading.Thread.Sleep(10); }
        Need(recGuest.State == DefenceState.Offered && recGuest.Request(recEnc, recGuest.Ticket, "attack:1000019:40000"),
             "v40 timeout test: fresh offer reopens after RecoverTimeout and accepts next choice");
        recSw.Restart();
        while (recGuest.State != DefenceState.Confirmed && recSw.ElapsedMilliseconds < 4000) { RecStep(); System.Threading.Thread.Sleep(10); }
        Need(recGuest.State == DefenceState.Confirmed && recLastDispatched == "attack:1000019:40000",
             "v40 timeout recovery completes cleanly without permanent turn deadlock");

        // 4. CoopMapMarkerPolicy + DiamondLink.TryGetRemoteAnyMap
        Need(CoopMapMarkerPolicy.Evaluate(false, 2074, 1400, false, true, true) == CoopMapMarkerMode.Hidden &&
             CoopMapMarkerPolicy.Evaluate(true, 2074, 1400, false, true, false) == CoopMapMarkerMode.Hidden &&
             CoopMapMarkerPolicy.Evaluate(true, 2074, 2074, false, true, false) == CoopMapMarkerMode.LocalMap &&
             CoopMapMarkerPolicy.Evaluate(true, 2074, 1400, false, false, true) == CoopMapMarkerMode.WorldMap &&
             CoopMapMarkerPolicy.Evaluate(true, 2074, 1, true, false, true) == CoopMapMarkerMode.WorldMap,
             "v40 CoopMapMarkerPolicy switches cleanly between Hidden, LocalMap (same map), and WorldMap (any map)");

        int anyPort;
        using (var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            anyPort = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
        string anyTok = Guid.NewGuid().ToString("N");
        using var anyHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", anyPort, anyTok);
        using var anyJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", anyPort, anyTok);
        anyHost.Publish(2074, 20, 30, 0, 20.0f, 30.0f, 0f, (byte)RoamingLocomotion.Idle);
        anyJoin.Publish(1400, 5, 5, 0, 5.0f, 5.0f, 0f, (byte)RoamingLocomotion.Idle);
        recSw.Restart();
        HerosAdventureCoop.Net.GridPosition seenAnyHost = default, seenAnyJoin = default;
        bool bothSawAny = false;
        while (!bothSawAny && recSw.ElapsedMilliseconds < 4000)
        {
            if (anyJoin.TryGetRemoteAnyMap(out seenAnyHost) && anyHost.TryGetRemoteAnyMap(out seenAnyJoin))
                bothSawAny = true;
            else System.Threading.Thread.Sleep(10);
        }
        Need(bothSawAny && seenAnyHost.Map == 2074 && seenAnyJoin.Map == 1400 &&
             !anyJoin.TryGetRemote(1400, out _) && !anyHost.TryGetRemote(2074, out _),
             "v40 DiamondLink.TryGetRemoteAnyMap reports cross-map peer location for WorldMap/battle-gate while TryGetRemote keeps roaming avatar hidden");
    }

    // v41: Direct-click Normal Attack (40000) resolution & smooth World Map partner sync (while battles/stash stay blocked)
    {
        var offerWithBasic = new[] { "wait", "attack:1000019:40000", "attack:1000019:40201", "move:12:14" };
        var offerNoBasic = new[] { "wait", "attack:1000019:40201", "move:12:14" };
        Need(MirrorInputMapper.ResolveDirectBasicAttack(1000019, offerWithBasic, new[] { 40000 }, out var basicCmd, out var basicErr) &&
             basicErr == null && basicCmd == "attack:1000019:40000" &&
             !MirrorInputMapper.ResolveDirectBasicAttack(1000099, offerWithBasic, new[] { 40000 }, out _, out _) &&
             !MirrorInputMapper.ResolveDirectBasicAttack(1000019, offerNoBasic, new[] { 40000 }, out _, out var noBasicErr) &&
             noBasicErr == "basic-attack-not-offered",
             "v41 MirrorInputMapper.ResolveDirectBasicAttack selects offered basic attack 40000 on enemy click and rejects out-of-range/unoffered targets");

        // World Map smooth sync over DiamondLink + RoamingSmoothFollower while CoopMapPolicy keeps battles & LiveStash blocked
        Need(!CoopMapPolicy.IsCoopBattleAllowed(1, isWorldMap: true, isStory: false, battleMode: 1) &&
             !CoopMapPolicy.IsLiveStashAllowed(1, isWorldMap: true, isRoamingMode: true, isLoadingMap: false),
             "v41 CoopMapPolicy still strictly blocks co-op battles and LiveStash on World Map (id=1)");

        int wmPort;
        using (var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
            wmPort = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
        string wmTok = Guid.NewGuid().ToString("N");
        using var wmHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", wmPort, wmTok);
        using var wmJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", wmPort, wmTok);
        wmHost.Publish(1, 120, -45, 0, 120.5f, -45.25f, 0f, (byte)RoamingLocomotion.Run);
        wmJoin.Publish(1, 100, -40, 0, 100.0f, -40.0f, 0f, (byte)RoamingLocomotion.Idle);
        var wmSw = System.Diagnostics.Stopwatch.StartNew();
        HerosAdventureCoop.Net.GridPosition seenWmHost = default;
        bool wmSynced = false;
        while (!wmSynced && wmSw.ElapsedMilliseconds < 4000)
        {
            if (wmJoin.TryGetRemoteAnyMap(out seenWmHost) && seenWmHost.Map == 1 && seenWmHost.HasWorld)
                wmSynced = true;
            else System.Threading.Thread.Sleep(10);
        }
        var wmFollower = new RoamingSmoothFollower(snapDistance: 250f);
        float x0 = seenWmHost.Wx.GetValueOrDefault() / 100f;
        float y0 = seenWmHost.Wy.GetValueOrDefault() / 100f;
        wmFollower.OnSample(1, x0, y0, 0f, RoamingLocomotion.Run, 1.0f);
        wmFollower.OnSample(1, x0 + 6.0f, y0 + 2.0f, 0f, RoamingLocomotion.Run, 1.04f);
        wmFollower.Step(0.02f, 1.06f);
        Need(wmSynced && MathF.Abs(x0 - 120.5f) < 0.02f && MathF.Abs(y0 - (-45.25f)) < 0.02f &&
             wmFollower.CurrentX > x0 && wmFollower.CurrentX < x0 + 6.0f,
             "v41 World Map partner head-icon syncs continuous float coords via DiamondLink and glides smoothly via RoamingSmoothFollower");
    }

    // v42: CoopNetworkPolicy (LAN / Radmin VPN / Tailscale subnets + fail-closed rules) & HMAC-authenticated DiamondLink
    {
        string baseTok = "00112233445566778899AABBCCDDEEFF";
        var defCfg = HerosAdventureCoop.Net.CoopNetworkPolicy.Validate(null, true, 32181, baseTok, out var defWarn);
        Need(!defCfg.AllowNonLoopback && defCfg.BindAddress == "127.0.0.1" && defCfg.HostAddress == "127.0.0.1" && defWarn == null,
             "v42 CoopNetworkPolicy defaults to strict 127.0.0.1 Loopback when config is absent");

        // Accepts LAN (192.168/16, 10/8, 172.16/12), Radmin VPN (26/8), Tailscale (100.64/10)
        foreach (string validIp in new[] { "192.168.1.10", "10.0.0.5", "172.20.4.9", "26.10.20.30", "100.80.1.5", "127.0.0.1" })
        {
            var joinCfg = HerosAdventureCoop.Net.CoopNetworkPolicy.Validate(new HerosAdventureCoop.Net.CoopNetworkRawConfig
            {
                AllowNonLoopback = true,
                BindAddress = "0.0.0.0",
                HostAddress = validIp,
                SharedSecret = "my-super-secret-passphrase-2026"
            }, isHost: false, 32181, baseTok, out var okWarn);
            Need(joinCfg.AllowNonLoopback && joinCfg.BindAddress == "0.0.0.0" && joinCfg.HostAddress == validIp && okWarn == null,
                 $"v42 CoopNetworkPolicy accepts allowed private/VPN hostAddress {validIp}");
        }

        // Rejects public internet IPs, link-local, 0.0.0.0 on Join, and short/missing sharedSecret (fail-closed -> Loopback)
        foreach (string badIp in new[] { "8.8.8.8", "1.1.1.1", "169.254.10.20", "100.128.0.1", "172.32.0.1", "0.0.0.0" })
        {
            var badCfg = HerosAdventureCoop.Net.CoopNetworkPolicy.Validate(new HerosAdventureCoop.Net.CoopNetworkRawConfig
            {
                AllowNonLoopback = true,
                BindAddress = "0.0.0.0",
                HostAddress = badIp,
                SharedSecret = "my-super-secret-passphrase-2026"
            }, isHost: false, 32181, baseTok, out var badWarn);
            Need(!badCfg.AllowNonLoopback && badCfg.HostAddress == "127.0.0.1" && !string.IsNullOrEmpty(badWarn),
                 $"v42 CoopNetworkPolicy rejects disallowed hostAddress {badIp} fail-closed");
        }

        var shortSecCfg = HerosAdventureCoop.Net.CoopNetworkPolicy.Validate(new HerosAdventureCoop.Net.CoopNetworkRawConfig
        {
            AllowNonLoopback = true,
            BindAddress = "0.0.0.0",
            HostAddress = "26.10.20.30",
            SharedSecret = "too-short"
        }, isHost: true, 32181, baseTok, out var shortWarn);
        Need(!shortSecCfg.AllowNonLoopback && shortWarn != null && shortWarn.Contains("missing-shared-secret", StringComparison.Ordinal),
             "v42 CoopNetworkPolicy rejects short sharedSecret (<16 chars) fail-closed back to Loopback");

        // DiamondLink non-loopback mode: binds 0.0.0.0, rejects wrong sharedSecret, and dynamically replies to authenticated Join
        int lanPort;
        using (var probe = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0)))
            lanPort = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint).Port;
        string secretGood = "valid-lan-vpn-shared-secret-2026";
        string secretWrong = "wrong-lan-vpn-shared-secret-9999";
        string derivedTok = HerosAdventureCoop.Net.CoopNetworkPolicy.DeriveSessionToken(baseTok, secretGood);

        using var lanHost = new HerosAdventureCoop.Net.DiamondLink(true, "127.0.0.1", lanPort, derivedTok, allowNonLoopback: true, bindIpv4: "0.0.0.0", sharedSecret: secretGood);
        using (var lanImpostor = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", lanPort, derivedTok, allowNonLoopback: true, bindIpv4: "0.0.0.0", sharedSecret: secretWrong))
        {
            lanHost.Publish(1400, 10, 10, 0, 10f, 10f, 0f, 0);
            lanImpostor.Publish(1400, 12, 10, 0, 12f, 10f, 0f, 0);
            System.Threading.Thread.Sleep(300);
            Need(!lanHost.TryGetRemote(1400, out _) && !lanImpostor.TryGetRemote(1400, out _),
                 "v42 DiamondLink drops packets signed with wrong sharedSecret");
        }

        using var lanJoin = new HerosAdventureCoop.Net.DiamondLink(false, "127.0.0.1", lanPort, derivedTok, allowNonLoopback: true, bindIpv4: "0.0.0.0", sharedSecret: secretGood);
        lanHost.Publish(1400, 15, 20, 0, 15.25f, 20.5f, 0f, (byte)RoamingLocomotion.Run);
        lanJoin.Publish(1400, 16, 20, 0, 16.0f, 20.0f, 0f, (byte)RoamingLocomotion.Walk);
        var lanSw = System.Diagnostics.Stopwatch.StartNew();
        bool lanConnected = false;
        while (!lanConnected && lanSw.ElapsedMilliseconds < 4000)
        {
            if (lanHost.TryGetRemote(1400, out var g) && lanJoin.TryGetRemote(1400, out var h) && g.X == 16 && h.X == 15)
                lanConnected = true;
            else System.Threading.Thread.Sleep(10);
        }
        Need(lanConnected, "v42 DiamondLink binds 0.0.0.0, authenticates HMAC Auth tags, and replies to dynamic Join endpoint");
    }
}

sealed class MockLiveStashBag : HerosAdventureCoop.Stash.ILiveStashBag
{
    private readonly Dictionary<int, int> bag;
    public MockLiveStashBag(Dictionary<int, int> initial) => bag = new Dictionary<int, int>(initial);
    public bool IsRoamingReady => true;
    public int CountOf(int itemId) => bag.TryGetValue(itemId, out int c) ? c : 0;
    public IReadOnlyDictionary<int, int> ReadEligiblePersonalItems() => new Dictionary<int, int>(bag);
    public bool CanDeposit(int itemId, int quantity, out string reason) { reason = CountOf(itemId) >= quantity ? null : "insufficient"; return reason == null; }
    public bool CanWithdraw(int itemId, int quantity, out string reason) { reason = null; return true; }
    public bool TryDebitPersonal(int itemId, int quantity, out string reason)
    {
        if (!CanDeposit(itemId, quantity, out reason)) return false;
        bag[itemId] -= quantity;
        if (bag[itemId] == 0) bag.Remove(itemId);
        return true;
    }
    public bool TryCreditPersonal(int itemId, int quantity, out string reason)
    {
        reason = null;
        bag[itemId] = CountOf(itemId) + quantity;
        return true;
    }
    public string GetItemName(int itemId) => "Item #" + itemId;
}
