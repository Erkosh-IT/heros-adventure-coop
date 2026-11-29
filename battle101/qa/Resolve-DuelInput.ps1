param([string]$Run,[string]$Command)
$r=(Resolve-Path $Run).Path
if($Command -ceq 'Host close,Join close,Host restart,Join restart,Host npc99 load_20310,Join npc99 load_20310'){
 $m=(Resolve-Path "$PSScriptRoot/../..").Path
 $state=Get-Content "$r/results/battle101-release-save.json" -Raw|ConvertFrom-Json
 $pin=Get-Content "$r/control/battle100-pilot.json" -Raw|ConvertFrom-Json
 if(!$state.Saved -or $state.Pilot -cne $pin.Pilot -or $state.Core -cne $pin.Candidate){throw 'Expected saved final-pin checkpoints'}
 $null=& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host close,Join close' -Wait
 $archived="$m/build/battle-0.10.1-$($pin.Pilot.Substring(0,8).ToLowerInvariant())/HerosAdventureCoop.BattlePilot.dll"
 $null=& "$PSScriptRoot/Change-Mode.ps1" -Run $r -Mode Coop -Pilot $archived -PilotHash $pin.Pilot
 return 'Host restart,Join restart,Host npc99 load_20310,Join npc99 load_20310'
}
if($Command -ceq 'Host npc99 pair' -and (Test-Path "$r/control/battle101-stop-repeated-waits.json") -and @(Get-PSCallStack|Where-Object {$_.ScriptName -like '*\Run-Victory.ps1'}).Count){
 $stop=Get-Content "$r/control/battle101-stop-repeated-waits.json" -Raw|ConvertFrom-Json
 $doc=Get-ChildItem "$r/results" -Directory -Filter 'npc99-???-Host'|Where-Object {Test-Path "$($_.FullName)/readback.json"}|Sort-Object Name -Descending|Select-Object -First 1
 $doc=Get-Content "$($doc.FullName)/readback.json" -Raw|ConvertFrom-Json
 if($doc.PID -eq $stop.HostPID -and $doc.Battle.Driver.Encounter -ceq $stop.Encounter){throw 'Stopped repeating native waits at the blocked physician counter to reroute on a disposable fresh run'}
}
if($Command -cne 'Host npc99 duel'){return $Command}
$hosts=Get-ChildItem "$r/results" -Directory -Filter 'npc99-???-Host'|Where-Object {Test-Path "$($_.FullName)/readback.json"}|Sort-Object Name -Descending
$latest=$hosts|Select-Object -First 1
if(!$latest){return $Command}
$doc=Get-Content "$($latest.FullName)/readback.json" -Raw|ConvertFrom-Json
if($doc.Native.Map -notin 20507,2250){return $Command}
$target=if($doc.Native.Map -eq 20507){20841}else{20741}
$pin=Get-Content "$r/control/battle100-pilot.json" -Raw|ConvertFrom-Json
$peer=Get-Content "$($latest.FullName.Replace('-Host','-Join'))/readback.json" -Raw|ConvertFrom-Json
foreach($v in $doc,$peer){
 if(!$v.Battle.ExternalPilot -or $v.Candidate -cne $pin.Candidate -or !$v.Native.Control -or $v.Native.Story -or $v.Native.Dialogue -or $v.Native.Map -ne $doc.Native.Map -or @($v.Native.Npcs|Where-Object Id -eq $target).Count -ne 1){throw 'Native shortcut requires a verified idle resident on both games'}
}
# Exercise the documented native desktop hotkey for a Host-initiated physician battle.
'Host key 118 500'
