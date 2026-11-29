param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[switch]$Trial,[switch]$PauseAtOffer,[ValidatePattern('^\d{3}$')][string]$AtShop)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$send="$PSScriptRoot/Send100.ps1"
$index=[ordered]@{Candidate=$CandidateHash;Status='RUNNING';Fixture='Friendly native duel with 20047 at grocery 20310';Consent='Observation and volunteering require separate Join actions'}
$indexFile=if($PauseAtOffer){"$b/battle100-reconnect-index.json"}else{"$b/battle100-index.json"}
function SaveIndex{$index|ConvertTo-Json -Depth 5|Set-Content $indexFile -Encoding UTF8}
function Step($cmd){& $send -Run $r -Lines $cmd -Wait}
function Pair{Step 'Host npc99 pair'}
function Read($tag,$role){$v=Get-Content "$b/npc99-$tag-$role/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json;if($v.Candidate -cne $CandidateHash -or $v.Role -cne $role){throw 'Wrong game snapshot'};$v}
function Until($key,$predicate,$attempts=8){
 for($i=0;$i -lt $attempts;$i++){
    $t=Pair;$h=Read $t Host;$j=Read $t Join
    if(&$predicate $h $j){$index[$key]=$t;SaveIndex;return $t}
 }
 throw "Missing live state at $key"
}
if(!$AtShop -and (Test-Path $indexFile)){throw 'One new disposable checkpoint per battle run'}
if($PauseAtOffer -and !$Trial){throw 'A consented bound native actor is required for disconnect testing'}
try{
  if($AtShop){
    if(!$PauseAtOffer){throw 'Only the fresh reconnect trial can resume at the grocery shop'}
    $old=Get-Content $indexFile -Raw|ConvertFrom-Json
    if($old.Status -cne 'STOPPED' -or $old.Candidate -cne $CandidateHash -or $old.Start -or $old.Trial){throw 'The previous attempt cannot be resumed'}
    foreach($role in 'Host','Join'){
      $now=Read $AtShop $role;$then=Read $old.Before $role
      if($now.PID -ne $then.PID -or $now.Native.Map -ne 20310 -or !$now.Native.Control -or $now.Native.Dialogue -or $now.Battle.HostState -or $now.Battle.RemoteState){throw "Expected the same idle $role in the grocery shop"}
    }
    [IO.File]::Copy($indexFile,"$b/battle100-reconnect-before-menu-close-$AtShop.json",$false)
    $index.Installed=$old.Installed;$index.Travel=$old.Travel;$index.PreDuelGreeting=$old.PreDuelGreeting;$index.Before=$AtShop;SaveIndex
  }else{
  $index.Installed=Pair;SaveIndex
  foreach($role in 'Host','Join'){
    $v=Read $index.Installed $role
    if($v.Native.Map -ne 1301 -or !$v.Native.Control){throw "Expected idle temple on $role"}
  }
  $index.Travel=Step 'Host npc99 twoshop';SaveIndex
  $null=Until Before {param($h,$j) $h.Native.Map -eq 20310 -and $j.Native.Map -eq 20310 -and $h.Native.Control -and $j.Native.Control}
  if($PauseAtOffer){
    $index.PreDuelGreeting=Step 'Host npc99 talk_20047,Join npc99 talk_20047,Host wait 1800,Host npc99 pair';SaveIndex
    $index.CloseGreeting=Step 'Host key 32 240,Join key 32 240,Host wait 1200,Host click 580 410,Join click 580 410,Host npc99 pair';SaveIndex
    foreach($role in 'Host','Join'){if(!(Read $index.CloseGreeting $role).Native.Control){throw "Greeting must be dismissed on $role"}}
  }
  }
  $index.Start=Step 'Host npc99 duel';SaveIndex
  $null=Until Invited {param($h,$j) $h.Battle.HostState -and $j.Battle.Invitation -and $j.Battle.Invitation -ne [Guid]::Empty.ToString()}
  $index.Accept=Step 'Join npc99 consent';SaveIndex
  $invitation=([guid](Read $index.Invited Join).Battle.Invitation).ToString('N')
  $hostState=(Read $index.Invited Host).Battle.HostState
  $seen=Select-String -LiteralPath "$b/npc99-$($index.Accept)-Join/BepInEx.log" -SimpleMatch "BATTLE100 REMOTE encounter=$invitation " | Where-Object {$_.Line.EndsWith(" native=$hostState",[StringComparison]::Ordinal)}
  if($seen){$index.Observing=$index.Accept;SaveIndex}else{$null=Until Observing {param($h,$j) $j.Battle.RemoteState -and $h.Battle.HostState}}
  $attached=$false
  if($Trial){
    $index.Volunteer=Step 'Join npc99 volunteer,Host npc99 observe';SaveIndex
    $donor=Read $index.Volunteer Host;$vol=Read $index.Volunteer Join;$local=$vol.Battle.Personal|ConvertFrom-Json
    if($vol.Battle.RemoteState -and $local.Descriptor -and $local.Descriptor -ceq $donor.Battle.VolunteerDescriptor){$index.Donor=$index.Volunteer;SaveIndex}
    else{$null=Until Donor {param($h,$j) $h.Battle.VolunteerDescriptor -and $j.Battle.RemoteState}}
    try{$index.Trial=Step 'Host npc99 trial';SaveIndex
        $trialEvidence=(Read $index.Trial Host).Battle.LastTrial|ConvertFrom-Json
        $attached=$trialEvidence.Status -ceq 'ATTACHED_BOUNDED_MATCH'
    }catch{
        $index.TrialFailure=$_.Exception.Message;SaveIndex
        throw 'Native materialization could not verify its invariants. Preserve this disposable checkpoint and inspect the roster before further actions.'
    }
  }
  $eligibleHost={param($h,$j)
    $state=$h.Battle.HostState|ConvertFrom-Json
    if($null -eq $state.control -or $state.control -notin 0,1){return $false}
    $personal=$h.Battle.Personal|ConvertFrom-Json
    $state.turn -eq $personal.InstanceId -and @($state.actors|Where-Object {$_[0] -eq $state.turn -and $_[3] -eq 0}).Count -eq 1
  }
  if($index.Trial -and (&$eligibleHost (Read $index.Trial Host) $null)){$index.HostTurn=$index.Trial;SaveIndex}
  elseif(!$attached){$null=Until HostTurn $eligibleHost}
  if($index.HostTurn){$index.Rest=Step 'Host npc99 rest';SaveIndex}
  if($attached){
    for($i=0;$i -lt 9;$i++){
      $t=Pair;$h=Read $t Host;$j=Read $t Join;$gate=$h.Battle.ActionGate|ConvertFrom-Json;$peer=$j.Battle.ActionGate|ConvertFrom-Json
      if($gate.Error -or $peer.Error){throw "Action witness stopped: $($gate.Error) $($peer.Error)"}
      if(!$index.Confirmed -and $gate.State -ceq 'Offered' -and $peer.State -ceq 'Offered'){
        $index.Offer=$t
        if($PauseAtOffer){$index.Status='PAUSED_AT_LIVE_OFFER';SaveIndex;return}
        $index.HostSuppression=Step 'Host npc99 hostblocked';SaveIndex
        $index.JoinRest=Step 'Join npc99 joinrest';SaveIndex
        $null=Until Confirmed {param($h,$j)
            $a=$h.Battle.ActionGate|ConvertFrom-Json;$p=$j.Battle.ActionGate|ConvertFrom-Json
            $a.State -ceq 'Confirmed' -and $p.State -ceq 'Confirmed' -and $a.NativeRequests -eq 1 -and $a.Event -ne 0
        }
        if($index.Rest){break}else{continue}
      }
      if($h.Battle.HostState){
        $state=$h.Battle.HostState|ConvertFrom-Json;$personal=$h.Battle.Personal|ConvertFrom-Json
        if($state.turn -eq $personal.InstanceId -and $state.control -in 0,1){
          if(!$index.Rest){$index.HostTurn=$t;$index.Rest=Step 'Host npc99 rest';SaveIndex}
          elseif(!$index.Confirmed){$null=Step 'Host npc99 waitturn'}
          if($index.Confirmed){break}
        }
      }
    }
    if(!$index.Confirmed -or !$index.Rest){throw 'No independently confirmed native actions for both roles within the bounded scheduler trial'}
  }
  $null=Until NextTurn {param($h,$j)
    if(!$h.Battle.HostState){return $false}
    $state=$h.Battle.HostState|ConvertFrom-Json
    $personal=$h.Battle.Personal|ConvertFrom-Json
    $h.Battle.RestSelected -and $state.turn -eq $personal.InstanceId -and $null -ne $state.control -and $state.control -in 0,1 -and @($state.actors|Where-Object {$_[0] -eq $state.turn -and $_[3] -eq 0}).Count -eq 1
  }
  if($attached){$index.Abandon=Step 'Host npc99 abandon'}else{$index.Auto=Step 'Host npc99 auto'};SaveIndex
  $index.Status='AWAIT_OUTCOME';SaveIndex
}catch{$index.Status='STOPPED';$index.Error=$_.Exception.Message;SaveIndex;throw}
