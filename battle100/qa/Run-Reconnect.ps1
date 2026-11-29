param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[ValidatePattern('^\d{3}$')][string]$AtShop,[ValidatePattern('^\d{3}$')][string]$ResumeDrop)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$send="$PSScriptRoot/Send100.ps1";$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$primary=Get-Content "$b/battle100-duel-verdict.json" -Raw|ConvertFrom-Json
if(!$primary.ProvenSharedNativeBattle -or !$primary.RemoteAgreesOnNativeOutcome -or !$primary.NativeReturn.Join -or $primary.Candidate -cne $CandidateHash -or
  (!$AtShop -and !$ResumeDrop -and (Test-Path "$b/battle100-reconnect-index.json"))){throw 'A completed, verified preceding battle is required'}
$helper="$r/control/Guest-LoadTemple99.ps1";$trusted="$mod/npc99/regression/Guest-LoadTemple99.ps1"
if(!(Test-Path $helper)){Copy-Item $trusted $helper}
if((Get-FileHash $helper).Hash -cne (Get-FileHash $trusted).Hash){throw 'Unrecognized native load helper'}
function Step($seq){& $send -Run $r -Lines $seq -Wait}
function Read($tag,$role){
 $v=Get-Content "$b/npc99-$tag-$role/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
 if($v.Candidate -cne $CandidateHash -or $v.Role -cne $role -or $v.PID -le 0){throw "Wrong $role process"}
 $v
}
function Gate($v){$v.Battle.ActionGate|ConvertFrom-Json}
$e=[ordered]@{Status='RUNNING';Core=$CandidateHash}
function Record{$e|ConvertTo-Json -Depth 7|Set-Content "$b/battle100-reconnect-verdict.json" -Encoding UTF8}
try{
 if($AtShop -and (Test-Path "$b/battle100-reconnect-verdict.json")){
    [IO.File]::Copy("$b/battle100-reconnect-verdict.json","$b/battle100-reconnect-before-$AtShop-verdict.json",$false)
 }
 if(!$ResumeDrop){Record
 if(!$AtShop){
 $e.InitialClose=Step 'Host close,Join close';Record
 $null=Step 'Host restart,Join restart'
 $null=& "$mod/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
 }
 $options=@{};if($AtShop){$options.AtShop=$AtShop}
 & "$PSScriptRoot/Run-Duel.ps1" -Run $r -CandidateHash $CandidateHash -Trial -PauseAtOffer @options
 $ix=Get-Content "$b/battle100-reconnect-index.json" -Raw|ConvertFrom-Json
 if($ix.Status -cne 'PAUSED_AT_LIVE_OFFER'){throw 'No outstanding native Join turn'}
 $h=Read $ix.Offer Host;$j=Read $ix.Offer Join;$offer=Gate $h;$old=Gate $j
 if($offer.State -cne 'Offered' -or $old.Ticket -cne $offer.Ticket -or !$offer.Ticket -or $offer.NativeRequests -ne 0 -or
   ($h.Battle.HostState|ConvertFrom-Json).turn -ne -1){throw 'Disconnect requires an unclaimed Join input'}
 $e.Offer=$ix.Offer;$e.Encounter=$offer.Encounter;$e.OriginalJoin=$j.PID;$e.HostPID=$h.PID;Record
 $e.Drop=Step 'Join close,Host wait 9000,Host npc99 observe';Record
 $stopped=Read $e.Drop Host;$hold=Gate $stopped
 if($stopped.PID -ne $h.PID -or $stopped.Battle.Ready -or $hold.Error -or $hold.State -cne 'Held' -or $hold.NativeRequests -ne 0 -or
   $hold.Event -ne 0 -or $hold.Encounter -cne $offer.Encounter){throw 'Disconnect did not preserve the native hold'}
 $e.Reload=Step 'Join restart,Join npc99 loadj';Record
 }else{
    $prior=Get-Content "$b/battle100-reconnect-verdict.json" -Raw|ConvertFrom-Json
    if($prior.Core -cne $CandidateHash -or !$prior.Offer -or !$prior.Drop){throw 'Existing disconnected trial required'}
    foreach($key in 'Offer','OriginalJoin','HostPID','Encounter','Drop'){$e[$key]=$prior.$key}
    $h=Read $prior.Offer Host;$j=Read $prior.Offer Join;$offer=Gate $h;$ix=@{Offer=$prior.Offer}
    $stopped=Read $prior.Drop Host;$hold=Gate $stopped
    if($hold.State -cne 'Held' -or $hold.NativeRequests -ne 0 -or $hold.Encounter -cne $offer.Encounter -or $stopped.PID -ne $h.PID){throw 'Original native hold is not verifiable'}
    $e.Reload=$ResumeDrop;Record
 }
 $ready=$false
 foreach($i in 1..4){
    $t=Step 'Join npc99 observe';$v=Read $t Join
    if($v.PID -ne $j.PID -and $v.Native.Map -eq 1301 -and $v.Native.Control -and !$v.Native.Dialogue){$e.FreshTemple=$t;Record;$ready=$true;break}
 }
 if(!$ready){throw 'New Join has not finished its native temple load'}
 $e.Travel=Step 'Join npc99 enter_20310';Record
 $e.Rejoined=Step 'Host npc99 pair';Record
 $fresh=Read $e.Rejoined Join
 if($fresh.PID -eq $j.PID -or $fresh.Native.Map -ne 20310 -or ([guid]$fresh.Battle.Invitation) -ne ([guid]$offer.Encounter) -or
   $fresh.Battle.RemoteState){throw 'Fresh Join must request observation of the original battle again'}
 $e.Observe=Step 'Join npc99 consent';$e.FreshState=Step 'Host npc99 pair';Record
 $remote=Read $e.FreshState Join;$hostState=Read $e.FreshState Host
 if(!$remote.Battle.RemoteState -or $remote.Battle.RemoteState -cne $hostState.Battle.HostState -or
   ($remote.Battle.RemoteState|ConvertFrom-Json).turn -ne -1){throw 'Fresh Join does not observe the same pending native turn'}
 $e.Volunteer=Step 'Join npc99 volunteer';$e.After=Step 'Host npc99 pair';Record
 $again=Read $e.After Join;$last=Read $e.After Host;$a=Gate $last;$peer=Gate $again
 if($last.PID -ne $h.PID -or $again.PID -ne $fresh.PID -or $a.State -cne 'Held' -or $peer.State -cne 'Held' -or
    $a.NativeRequests -ne 0 -or $a.Event -ne 0 -or $a.Error -or $peer.Error -or $last.Battle.HostState -cne $again.Battle.RemoteState -or
    $again.Native.Pills -ne $j.Native.Pills -or $last.Native.Pills -ne $h.Native.Pills){throw 'An outstanding action was reopened, applied or diverged after reconnect'}
 $e.NewJoin=$fresh.PID;$e.NativeRequestsAfterReconnect=$a.NativeRequests;$e.FinalActionState=$a.State;$e.Status='PASS';Record
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Record;throw}
