param([Parameter(Mandatory)][string]$Run,[ValidatePattern('^\d{3}$')][string]$LoadedTag,[ValidatePattern('^\d{3}$')][string]$BoundStage)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results"
$pin=Get-Content "$r/control/battle100-pilot.json" -Raw|ConvertFrom-Json
$out="$b/battle101-release-reconnect.json"
if(((Test-Path $out) -and !$LoadedTag -and !$BoundStage) -or (Test-Path "$b/done.txt")){throw 'Fresh release reconnect trial required'}
$v=@(Get-ChildItem $b -Filter 'battle101-victory-*.json'|ForEach-Object{Get-Content $_.FullName -Raw|ConvertFrom-Json}|Where-Object {$_.Pilot -ceq $pin.Pilot -and $_.NativeOutcome -ceq 'Win'})
if(!$v.Count){throw 'Expected previously verified victory on the installed pilot'}
$helper="$r/control/Guest-LoadTemple99.ps1";$trusted="$m/npc99/regression/Guest-LoadTemple99.ps1"
if(!(Test-Path $helper)){[IO.File]::Copy($trusted,$helper)}
if((Get-FileHash $helper).Hash -cne (Get-FileHash $trusted).Hash){throw 'Unrecognized native load helper'}
$e=[ordered]@{Status='RUNNING';Pilot=$pin.Pilot;Core=$pin.Candidate;Scope='Join closes on a fresh offer after committing one native Wait'}
function Save{$e|ConvertTo-Json -Depth 7|Set-Content $out -Encoding UTF8}
function Step($line){& "$PSScriptRoot/Send101.ps1" -Run $r -Lines $line -Wait}
function Read($tag,$side){Get-Content "$b/npc99-$tag-$side/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json}
function Need($ok,$why){if(!$ok){throw $why}}
function Gate($v){$v.Battle.ActionGate|ConvertFrom-Json}
try{
 if($BoundStage){
   $failed=Get-Content $out -Raw|ConvertFrom-Json;$observed=Read $BoundStage Host;$g=Gate $observed
   Need ($failed.Status -ceq 'FAIL' -and $failed.Pilot -ceq $pin.Pilot -and !$failed.FirstOffer -and $observed.Candidate -ceq $pin.Candidate -and $g.Bound -ne 0 -and !$g.NativeRequests -and !$g.Error) 'Expected an already bound native fighter without an earlier Join action'
   [IO.File]::Copy($out,"$b/battle101-reconnect-menu-$BoundStage.json",$false)
   if(Test-Path "$b/battle101-first-offer.json"){[IO.File]::Copy("$b/battle101-first-offer.json","$b/battle101-first-offer-before-menu-$BoundStage.json",$false)}
   $e.Close=$failed.Close;$e.TempleCheckpoint=$failed.TempleCheckpoint;$e.Load=$failed.Load
 }elseif($LoadedTag){
   $failed=Get-Content $out -Raw|ConvertFrom-Json
   Need ($failed.Status -ceq 'FAIL' -and $failed.Pilot -ceq $pin.Pilot -and $failed.TempleCheckpoint -and !$failed.FirstOffer -and !(Test-Path "$b/battle100-reconnect-index.json") -and (Get-Content "$b/$LoadedTag.status" -Raw).Trim() -ceq 'OK') 'Only an unstarted battle with a newly verified native load may resume'
   [IO.File]::Copy($out,"$b/battle101-reconnect-title-attempt-$($failed.TempleCheckpoint).json",$false)
   $e.Close=$failed.Close;$e.TempleCheckpoint=$failed.TempleCheckpoint;$e.Load=$LoadedTag
 }else{
 Save
 $e.Close=Step 'Host close,Join close'
 if(Test-Path "$b/battle101-release-save.json"){
   $restore="$r/control/Guest-Restore99.ps1";$trustedRestore="$m/npc99/regression/Guest-Restore99.ps1"
   if(!(Test-Path $restore)){[IO.File]::Copy($trustedRestore,$restore)}
   Need ((Get-FileHash $restore).Hash -ceq (Get-FileHash $trustedRestore).Hash) 'Unknown restore helper'
   $e.TempleCheckpoint=Step 'Host npc99 restorej'
 }
 $null=Step 'Host restart,Join restart'
 $e.Load=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
 }
 Save
 # Use the same battle setup/volunteer/binding as the original reconnect harness; the disconnection
 # itself takes place after the first native choice, with a new outstanding offer.
 $prepare=@{};if($BoundStage){$prepare.BoundStage=$BoundStage}
 $first=& "$PSScriptRoot/Prepare-Offer.ps1" -Run $r -Candidate $pin.Candidate @prepare
 Need ($first.Status -ceq 'PAUSED_AT_LIVE_OFFER') 'Initial native offer missing'
 $e.FirstOffer=$first.Offer
 $h=Read $e.FirstOffer Host;$j=Read $e.FirstOffer Join;$initial=Gate $h
 $e.HostPID=$h.PID;$e.JoinPID=$j.PID;$e.Encounter=$initial.Encounter
 $e.Commit=Step 'Join npc99 joinrest';Save
 for($k=0;$k -lt 8;$k++){
   $t=Step 'Host npc99 pair';$h=Read $t Host;$j=Read $t Join;$g=Gate $h;$p=Gate $j
   Need (!$g.Error -and $g.State -cne 'Held' -and $g.NativeRequests -le 1) 'Initial receipt failed'
   if($g.State -ceq 'Offered' -and $p.Ticket -ceq $g.Ticket -and $g.Ticket -cne $initial.Ticket -and $g.NativeRequests -eq 1 -and @($g.History).Count -eq 1 -and $g.History[0].Choice -ceq 'wait'){$e.Before=$t;break}
   $native=$h.Battle.HostState|ConvertFrom-Json
   if($native.turn -eq 100401 -and $native.control -in 0,1 -and !$h.Battle.Driver.Armed){$null=Step 'Host npc99 waitturn'}
 }
 Need ($e.Before) 'Second native offer absent'
 $e.Drop=Step 'Join close,Host wait 9000,Host npc99 observe';$drop=Read $e.Drop Host;$g=Gate $drop
 Need ($drop.PID -eq $e.HostPID -and !$drop.Battle.Ready -and $g.State -ceq 'Held' -and $g.NativeRequests -eq 1) 'Disconnection did not hold outstanding input'
 $e.Fresh=Step 'Join restart,Join npc99 loadj'
 for($k=0;$k -lt 5;$k++){$t=Step 'Join npc99 observe';$j=Read $t Join;if($j.Native.Map -eq 1301 -and $j.Native.Control -and $j.PID -ne $e.JoinPID){$e.NewJoinPID=$j.PID;break}}
 Need ($e.NewJoinPID) 'Fresh Join missing'
 $e.Travel=Step 'Join npc99 enter_20310';$t=Step 'Host npc99 pair';$j=Read $t Join
 Need ($j.Native.Map -eq 20310 -and [guid]$j.Battle.Invitation -eq [guid]$e.Encounter -and !$j.Battle.RemoteState) 'Expected a fresh invitation on the same authoritative battle'
 $e.Consent=Step 'Join npc99 consent';$null=Step 'Host npc99 pair'
 $e.Volunteer=Step 'Join npc99 volunteer';$e.After=Step 'Host npc99 pair'
 $h=Read $e.After Host;$j=Read $e.After Join;$g=Gate $h;$p=Gate $j
 $e.ReplayedNativeActions=$g.NativeRequests-1
 Need ($e.ReplayedNativeActions -eq 0 -and $g.State -ceq 'Held' -and $p.State -ceq 'Held' -and $h.Battle.HostState -ceq $j.Battle.RemoteState -and $g.History[0].Ticket -ceq $initial.Ticket) 'Committed receipt changed'
 $e.Status='PASS';Save
 & "$PSScriptRoot/../Verify-Reconnect.ps1" -Run $r -Pilot $pin.Pilot -Core $pin.Candidate
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
