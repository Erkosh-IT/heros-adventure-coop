$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$qa="$mod/npc99/qa"
$gen=[IO.Directory]::CreateDirectory("$PSScriptRoot/gen").FullName
function Replace([string]$value,[string]$old,[string]$new){
    if([regex]::Matches($value,[regex]::Escape($old)).Count -ne 1){throw "Changed QA template: $old"}
    $value.Replace($old,$new)
}
$observer=[IO.File]::ReadAllText("$qa/NpcActions.cs")
$observer=Replace $observer 'campaign=Guid.Parse' 'BattleFixture.Configure(role,int.Parse(cfg.SkipWhile(l=>l.Trim()!="[Network]").Skip(1).TakeWhile(l=>!l.Trim().StartsWith("[")).Single(l=>l.StartsWith("Port = ",StringComparison.Ordinal)).Substring(7)),Value("SessionToken"));campaign=Guid.Parse'
$observer=Replace $observer 'next=Environment.TickCount64+150;' 'next=Environment.TickCount64+150;BattleFixture.Pump();'
$observer=Replace $observer 'if(op=="fixture")' 'BattleFixture.Act(op,role); if(op=="fixture")'
$observer=Replace $observer 'op is "observe" or "fixture"' 'op is "observe" or "duel" or "consent" or "waitturn" or "cancelmove" or "volunteer" or "trial" or "hostblocked" or "joinrest" or "aftertrial" or "abandon" or "rest" or "auto" or "fixture"'
# The roaming probe may be unavailable mid-battle. Preserve its explicit error while capturing the real game screen and personal state.
$observer=Replace $observer 'using var payload=JsonDocument.Parse(NpcProbe.Observe());' @'
string observed;
            try{observed=NpcProbe.Observe();}catch(Exception e){observed=JsonSerializer.Serialize(new {ReadError=e.GetBaseException().Message});}
            using var payload=JsonDocument.Parse(observed);
'@
[IO.File]::WriteAllText("$gen/NpcActions.cs",$observer)
$observer=Replace $observer 'var state=new {Personal=' 'var state=new {Battle=BattleFixture.Link(),Personal='
[IO.File]::WriteAllText("$gen/NpcActions.cs",$observer)
$build=[IO.File]::ReadAllText("$mod/playable98/qa/Build-Bot.ps1")
$sources='"$PSScriptRoot/StashActions.cs","$PSScriptRoot/StockDialogs.cs"'
$b=$build.Replace('HerosAdventureCoop.QA.StashActions.dll','HerosAdventureCoop.QA.NpcActions.dll')
$b=Replace $b $sources '"$PSScriptRoot/gen/NpcActions.cs","$PSScriptRoot/BattleFixture.cs","$PSScriptRoot/../experimental/NativeSummonTrial.cs","$PSScriptRoot/../experimental/StarterProjection.cs","$PSScriptRoot/../loadout/GuestStarterLoadout.cs","$PSScriptRoot/../actions/NativeDefenceGate.cs","$PSScriptRoot/../actions/NativeDefenceWitness.cs","$PSScriptRoot/../actions/DefenceChannel.cs","$PSScriptRoot/../../net/UdpWire.cs","$PSScriptRoot/../../withdrawal/WithdrawalWire.cs","$PSScriptRoot/../native/GuestCombatDescriptor.cs","$PSScriptRoot/../../npc99/native/NpcProbe.cs","$PSScriptRoot/../../npc99/native/NpcFixture.cs","$PSScriptRoot/../../npc99/native/NpcSaveProbe.cs"'
$b=$b.Replace("'UnityEngine.CoreModule',","'UnityEngine.Physics2DModule','UnityEngine.InputLegacyModule','UnityEngine.AnimationModule','UnityEngine.CoreModule',")
[IO.File]::WriteAllText("$PSScriptRoot/.compile-observer.ps1",$b)
try{& "$PSScriptRoot/.compile-observer.ps1"|Out-Host}finally{[IO.File]::Delete("$PSScriptRoot/.compile-observer.ps1")}
$bot=[IO.File]::ReadAllText("$mod/playable98/qa/StashActions.cs")
[IO.File]::WriteAllText("$gen/StashActions.cs",(Replace $bot 'new Version(0,9,8,0)' 'new Version(0,10,0,0)'))
$b=Replace $build $sources '"$PSScriptRoot/gen/StashActions.cs","$PSScriptRoot/../../playable98/qa/StockDialogs.cs"'
[IO.File]::WriteAllText("$PSScriptRoot/.compile-adapter.ps1",$b)
try{& "$PSScriptRoot/.compile-adapter.ps1"|Out-Host}finally{[IO.File]::Delete("$PSScriptRoot/.compile-adapter.ps1")}
$guest=[IO.File]::ReadAllText("$qa/Guest-Npc99.ps1")
$guest=Replace $guest 'pair|twotravel|' 'pair|twoshop|twotravel|'
$guest=Replace $guest 'if($Action -in ''pair'',''twotravel'')' 'if($Action -in ''pair'',''twoshop'',''twotravel'')'
$guest=Replace $guest '$individual=if($Action -ceq ''twotravel'')' '$individual=if($Action -ceq ''twoshop''){''enter_20310''}elseif($Action -ceq ''twotravel'')'
$guest=Replace $guest '^(install|observe' '^(settle|install|duel|consent|waitturn|cancelmove|volunteer|trial|hostblocked|joinrest|aftertrial|abandon|rest|auto|observe'
$guest=Replace $guest 'if($Action -in ''observe'',''fixture''' 'if($Action -in ''duel'',''consent'',''waitturn'',''cancelmove'',''volunteer'',''trial'',''hostblocked'',''joinrest'',''aftertrial'',''abandon'',''rest'',''auto'',''observe'',''fixture'''
$guest=Replace $guest "  if(`$Action -ceq 'manual')" "  if(`$Action -ceq 'settle'){& `"`$PSScriptRoot/Guest-AdvanceDefeat.ps1`" -Role `$Role -Tag `$Tag;return}`r`n  if(`$Action -ceq 'manual')"
$guest=Replace $guest '$snap+=@(' @'
      $conf="C:/HeroDual/$s/BepInEx/config/local.herosadventure.coop.diagnostics.cfg"
      $settings=[IO.File]::ReadAllText($conf)
      if($settings -notmatch '(?m)^IPv4 = 127\.0\.0\.1\s*$'){throw 'Loopback required'}
      if($settings -notmatch '(?m)^\[Battle\]'){[IO.File]::AppendAllText($conf,[environment]::NewLine+"[Battle]"+[environment]::NewLine+"Enabled = true"+[environment]::NewLine)}
      elseif([regex]::Match($settings,'(?ms)^\[Battle\][^\r\n]*(.*?)(?=^\[|\z)').Groups[1].Value -notmatch '(?m)^Enabled = true\s*$'){throw 'Unexpected battle section'}
      if(Test-Path "$PSScriptRoot/battle100-pilot.json"){& "$PSScriptRoot/Guest-InstallPilot.ps1" -Role $s -CandidateHash $cfg.Candidate}
      $snap+=@(
'@
$guest=Replace $guest 'finally{
 $log=' ('finally{
 try{& "$PSScriptRoot/Guest-InspectTransport.ps1" -Role $Role -Destination $dest}catch{$_.Exception.Message|Set-Content "$dest/transport-error.txt"}
 foreach($trace in Get-ChildItem "$be/coop-diagnostics","$be/../coop-diagnostics" -File -Filter "battle100*.ndjson" -ErrorAction SilentlyContinue){
   $reader=[IO.File]::Open($trace.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
   try{
     $bytes=New-Object byte[] $reader.Length
     $count=0;while($count -lt $bytes.Length){$n=$reader.Read($bytes,$count,$bytes.Length-$count);if(!$n){break};$count+=$n}
   }finally{$reader.Dispose()}
   while($count -gt 0 -and $bytes[$count-1] -ne 10){$count--}
   $output=[IO.File]::Create("$dest/$($trace.Name)");try{$output.Write($bytes,0,$count)}finally{$output.Dispose()}
 }
 $log=')
[IO.File]::WriteAllText("$gen/Guest-Npc99.ps1",$guest,[Text.UTF8Encoding]::new($true))
$send=[IO.File]::ReadAllText("$qa/Send99.ps1")
$send=Replace $send 'pair|twotravel|' 'pair|twoshop|twotravel|'
$send=Replace $send 'npc99 (observe|install' 'npc99 (settle|duel|consent|waitturn|cancelmove|volunteer|trial|hostblocked|joinrest|aftertrial|abandon|rest|auto|observe|install'
[IO.File]::WriteAllText("$PSScriptRoot/Send100.ps1",$send,[Text.UTF8Encoding]::new($true))
