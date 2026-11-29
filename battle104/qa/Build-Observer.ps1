param()
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$qa="$mod/battle100/qa"
$gen=[IO.Directory]::CreateDirectory("$PSScriptRoot/gen").FullName
function UniqueReplace($s,$a,$b){
 if([regex]::Matches($s,[regex]::Escape($a)).Count -ne 1){throw "QA adapter input changed at $a"}
 $s.Replace($a,$b)
}
$fixture=[IO.File]::ReadAllText("$qa/BattleFixture.cs")
$fixture=UniqueReplace $fixture 'if(external){if(role!="Join" || !(bool)Public("RequestRest"))throw new InvalidOperationException("External native offer unavailable");return;}' 'if(external){PanelProbe.ClickWait();return;}'
$fixture=UniqueReplace $fixture 'return new {Invitation=' 'return new {JoinPanel=PanelProbe.Read(),Invitation='
$fixture=UniqueReplace $fixture 'if(external || gateError!=null)return;' 'if(external){if(!actionHost)PanelProbe.ObserveOutcome(Field("LastCompletedState")?.ToString());return;}if(gateError!=null)return;'
$fixture=UniqueReplace $fixture 'static bool started;' 'static bool started; static bool single;'
$fixture=UniqueReplace $fixture 'actionHost=role=="Host";actionPort=port;' 'actionHost=role=="Host";actionPort=port;single=actionHost && File.Exists(@"C:\HeroSmoke\battle101-single.flag");'
$fixture=UniqueReplace $fixture 'if(external){if(!actionHost)PanelProbe' 'if(single)return;if(external){if(!actionHost)PanelProbe'
$fixture=UniqueReplace $fixture 'ExternalPilot=external,StockButtons=' 'SoloControl=single,Solo=single?SoloFixture.Proof():null,ExternalPilot=external && !single,StockButtons='
$fixture=UniqueReplace $fixture 'ActionGate=external?' 'ActionGate=single?null:external?'
$fixture=UniqueReplace $fixture 'if(op=="volunteer")' 'if(single && op is "duel" or "rest" or "auto" or "abandon")SoloFixture.RequireSingle();if(op=="volunteer")'
$fixture=UniqueReplace $fixture 'if(external)Public("StartDuel");else' 'if(external && !single)Public("StartDuel");else'
$fixture=UniqueReplace $fixture 'if(external){Public("TestHostAuto");hostAutoChecked=true;}' 'if(external && !single){Public("TestHostAuto");hostAutoChecked=true;}'
$fixture=UniqueReplace $fixture 'abandonSelected || !external || !((string)Public("Evidence")).Contains("\"State\":\"Confirmed\"")' 'abandonSelected || (!single && (!external || !((string)Public("Evidence")).Contains("\"State\":\"Confirmed\"")))'
$fixture=UniqueReplace $fixture 'if(single)return;if(external)' 'if(single)return;VictoryDriver.Tick();if(external)'
$fixture=UniqueReplace $fixture 'return new {JoinPanel=PanelProbe.Read(),' 'var registry=GameCharacterManager.HasInstance ? GameCharacterManager.Instance.SaveData : null; return new {Bag=BattleBagRead.Snapshot(),Registry=registry==null || !PlayerTeamManager.HasInstance ? null : new {Count=registry.createdCharacter.Count,Counter=registry.createdInstanceCount,Party=PlayerTeamManager.Instance.TeamSize},Residents=opResidents,Driver=VictoryDriver.Evidence(),JoinPanel=PanelProbe.Read(),'
$fixture=UniqueReplace $fixture 'if(single && op is' 'if(op is "gueststrike" or "hoststrike" or "bothstrike"){if(single)throw new InvalidOperationException("Co-op required");VictoryDriver.Arm(actionHost,op);return;}if(single && op is'
$fixture=UniqueReplace $fixture 'static bool started; static bool single;' 'static bool started; static bool single; static string opResidents;'
$fixture=UniqueReplace $fixture 'Bag=BattleBagRead.Snapshot(),' 'RegistryWitness=RegistryWitness.Read(),Bag=BattleBagRead.Snapshot(),'
$fixture=UniqueReplace $fixture 'if(op is "gueststrike"' 'if(op=="residents"){opResidents=(string)Public("ResidentCandidates");return;}if(op is "gueststrike"'
$fixture=UniqueReplace $fixture 'if(op=="residents")' 'if(op=="learn102"){SkillFixture.Learn(role);return;}if(op=="residents")'
$fixture=UniqueReplace $fixture 'return new {RegistryWitness=RegistryWitness.Read(),' 'return new {DonorSkill=SkillFixture.Read(),RegistryWitness=RegistryWitness.Read(),'
[IO.File]::WriteAllText("$gen/BattleFixture.cs",$fixture)
$actions=[IO.File]::ReadAllText("$qa/gen/NpcActions.cs")
$actions=UniqueReplace $actions 'op is "observe" or "duel"' 'op is "gueststrike" or "hoststrike" or "bothstrike" or "learn102" or "residents" or "observe" or "duel"'
$actions=UniqueReplace $actions 'or 1108 or 20310);' 'or 1108 or 20310) || (fields[0]=="enter" && n is 20507 or 2250);'
[IO.File]::WriteAllText("$gen/NpcActions.cs",$actions)
$travel=[IO.File]::ReadAllText("$mod/npc99/native/NpcFixture.cs")
$travel=UniqueReplace $travel '|| map==20310;' '|| map==20310 || map==20507 || map==2250;'
$travel=UniqueReplace $travel '20310=>new[]{20310,5,0},' '2250=>new[]{2250,32,25},20507=>new[]{20507,0,4},20310=>new[]{20310,5,0},'
$travel=UniqueReplace $travel '(map!=20310 || c.TempleteUid==20047) && Ordinary(c)' '(map!=20310 || c.TempleteUid==20047) && (map!=20507 || (c.TempleteUid==20841 && c.InstanceId==20841 && c.CurHp==300)) && (map!=2250 || (c.TempleteUid==20741 && c.InstanceId==20741 && c.CurHp==350)) && Ordinary(c)'
[IO.File]::WriteAllText("$gen/NpcFixture.cs",$travel)
$b=[IO.File]::ReadAllText("$mod/playable98/qa/Build-Bot.ps1")
$b=$b.Replace('HerosAdventureCoop.QA.StashActions.dll','HerosAdventureCoop.QA.NpcActions.dll').Replace("'UnityEngine.CoreModule',","'UnityEngine.Physics2DModule','UnityEngine.InputLegacyModule','UnityEngine.AnimationModule','UnityEngine.CoreModule',")
$files=@("$mod/battle103/qa/VictoryDriver.cs","$mod/battle101/qa/SoloFixture.cs","$mod/battle101/qa/PanelProbe.cs","$gen/BattleFixture.cs","$gen/NpcActions.cs","$mod/battle100/experimental/NativeSummonTrial.cs","$mod/battle100/experimental/StarterProjection.cs","$mod/battle100/loadout/GuestStarterLoadout.cs","$mod/battle100/actions/NativeDefenceGate.cs","$mod/battle100/actions/NativeDefenceWitness.cs","$mod/battle100/actions/DefenceChannel.cs","$mod/net/UdpWire.cs","$mod/withdrawal/WithdrawalWire.cs","$mod/battle100/native/GuestCombatDescriptor.cs","$mod/npc99/native/NpcProbe.cs","$mod/npc99/native/NpcFixture.cs","$mod/npc99/native/NpcSaveProbe.cs")
$files += "$PSScriptRoot/SkillFixture.cs","$mod/battle101/actions/research/BattleBagRead.cs","$mod/battle101/qa/NativeRoute.cs","$mod/battle101/qa/RegistryWitness.cs"
$b=UniqueReplace $b '"$PSScriptRoot/StashActions.cs","$PSScriptRoot/StockDialogs.cs"' (($files|ForEach-Object {'"'+$_+'"'}) -join ',')
$probe=[IO.File]::ReadAllText("$mod/npc99/native/NpcSaveProbe.cs")
$probe=UniqueReplace $probe 'GraphRows=graphs.Count,' 'GraphEntries=graphs.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),GraphRows=graphs.Count,'
[IO.File]::WriteAllText("$gen/NpcSaveProbe.cs",$probe)
$b=$b.Replace("$mod/npc99/native/NpcSaveProbe.cs","$gen/NpcSaveProbe.cs")
$b=$b.Replace("$mod/npc99/native/NpcFixture.cs","$gen/NpcFixture.cs")
$b=$b.Replace('$PSScriptRoot/../../..',"$mod/..").Replace('$PSScriptRoot/bin',"$PSScriptRoot/bin")
[IO.File]::WriteAllText("$gen/Compile.ps1",$b)
& "$gen/Compile.ps1"


