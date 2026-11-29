param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$FinalPair)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$idx=Get-Content "$b/battle100-index.json" -Raw | ConvertFrom-Json
if($idx.Candidate -cne $CandidateHash){throw 'Wrong indexed candidate'}
function Read($tag,$role){
 $dir="$b/npc99-$tag-$role"
 $v=Get-Content -Encoding UTF8 "$dir/readback.json" -Raw|ConvertFrom-Json
 if($v.Candidate -cne $CandidateHash -or $v.Role -cne $role -or $v.PID -le 0 -or (Get-Item "$dir/screen.png").Length -lt 1024){throw "Invalid observation $tag $role"}
 $v
}
$before=Read $idx.Before Host;$other=Read $idx.Before Join
$last=Read $FinalPair Host;$peer=Read $FinalPair Join
if($before.PID -ne $last.PID -or $other.PID -ne $peer.PID -or $before.PID -eq $other.PID -or $before.Campaign -cne $other.Campaign){throw 'Mismatched game processes or campaign'}
$trace=@(Get-Content -Encoding UTF8 "$b/npc99-$FinalPair-Host/battle100.ndjson" |% {$_|ConvertFrom-Json}|? {$_.pid -eq $last.PID})
$remoteTrace=@(Get-Content -Encoding UTF8 "$b/npc99-$FinalPair-Join/battle100.ndjson"|% {$_|ConvertFrom-Json}|? {$_.pid -eq $peer.PID})
foreach($stream in @(@{Role='Host';Rows=$trace},@{Role='Join';Rows=$remoteTrace})){
 if(@($stream.Rows|Where-Object {$_.kind -ceq 'trace-gap' -and [datetime]$_.utc -ge [datetime]$before.Utc}).Count){throw "Incomplete battle evidence on $($stream.Role): a trace gap followed the pre-battle observation"}
}
$hReady=@($trace|Where-Object {$_.role -ceq 'Host' -and $_.kind -ceq 'observer-ready' -and [datetime]$_.utc -le [datetime]$before.Utc})[-1]
$jReady=@($remoteTrace|Where-Object {$_.role -ceq 'Join' -and $_.kind -ceq 'observer-ready' -and [datetime]$_.utc -le [datetime]$other.Utc})[-1]
if(!$hReady -or !$jReady){throw 'Missing observer process boundary'}
$trace=@($trace|Where-Object {[datetime]$_.utc -ge [datetime]$hReady.utc})
$remoteTrace=@($remoteTrace|Where-Object {[datetime]$_.utc -ge [datetime]$jReady.utc})
$ent=@($trace|? kind -ceq 'battle-start')
if($ent.Count -ne 1 -or $ent[0].role -cne 'Host'){throw 'Expected a single native Host battle'}
$enc=([guid]$ent[0].encounter).ToString('N')
$states=@($trace|? {$_.kind -ceq 'state' -and ([guid]$_.encounter).ToString('N') -ceq $enc}|% details)
if(!$states){throw 'Missing native state samples'}
$joinLog=Get-Content -Encoding UTF8 "$b/npc99-$FinalPair-Join/BepInEx.log"
$applied=@(foreach($line in $joinLog){if($line -cmatch "BATTLE100 REMOTE encounter=$enc revision=(\d+) native=(.+)$"){[pscustomobject]@{Revision=[long]$matches[1];Body=$matches[2]}}})
$lastRevision=0
foreach($sample in $applied){
 if($sample.Revision -le $lastRevision -or $sample.Body -cnotin $states){throw 'Remote sample does not match native Host history'}
 $lastRevision=$sample.Revision
}
$complete=@($trace|? kind -ceq 'battle-complete')
$closed=@(foreach($line in $joinLog){if($line -cmatch "BATTLE100 CLOSED encounter=$enc native=(.+)$"){$matches[1]}})
$sameOutcome=$false
if($complete.Count -eq 1 -and $closed.Count -eq 1 -and $closed[0] -cin $states){$end=$closed[0]|ConvertFrom-Json;$sameOutcome=$end.outcome -ceq $complete[0].details}
if(!$sameOutcome -and $complete.Count -eq 1){
 foreach($sample in $applied){
   $state=$sample.Body|ConvertFrom-Json
   if($state.outcome -and $state.outcome -ceq $complete[0].details){$sameOutcome=$true}
 }
}
function Personal($pre,$post){
 $result=[ordered]@{}
 foreach($key in 'TagDigest','GraphDigest','FactionDigest','RelationDigest','Loyalty'){
   if($null -eq $pre.Personal.$key -or $null -eq $post.Personal.$key){throw "Missing personal field $key"}
   $result[$key]=@{Before=$pre.Personal.$key;After=$post.Personal.$key;Changed=($pre.Personal.$key -cne $post.Personal.$key)}
 }
 $result['RevivalPills']=@{Before=$pre.Native.Pills;After=$post.Native.Pills}
 if($pre.Battle.Personal -and $post.Battle.Personal){
   $source=$pre.Battle.Personal|ConvertFrom-Json;$dest=$post.Battle.Personal|ConvertFrom-Json
   if($source.ReadError -or $dest.ReadError -or $source.Role -cne $dest.Role -or $source.Pid -ne $dest.Pid){throw 'Missing native identity or individual graph data'}
   $keys=@(@($source.Objectives.psobject.Properties.Name)+@($dest.Objectives.psobject.Properties.Name)|Sort-Object -Unique)
   if($keys.Count -gt 256){throw 'Graph evidence exceeds bounded source'}
   $changed=@(foreach($key in $keys){$prior=$source.Objectives.psobject.Properties[$key];$next=$dest.Objectives.psobject.Properties[$key]
      if($null -eq $prior -or $null -eq $next -or $prior.Value -cne $next.Value){@{Graph=$key;Before=$prior.Value;After=$next.Value}}})
   $result['Character']=@{InstanceId=$source.InstanceId;Template=$source.TempleteUid;LevelBefore=$source.Level;LevelAfter=$dest.Level;HPBefore=$source.CurHp;HPAfter=$dest.CurHp;EPBefore=$source.CurEp;EPAfter=$dest.CurEp}
   $result['Objectives']=@{Before=@($source.Objectives.psobject.Properties).Count;After=@($dest.Objectives.psobject.Properties).Count;Changed=$changed}
 }
 $result
}
$nativeStates=@($states|% {$_|ConvertFrom-Json})
$hp=@($nativeStates|% {foreach($actor in $_.actors){[pscustomobject]@{Actor=$actor[0];Team=$actor[2];Ai=$actor[3];HP=$actor[6]}}})
$roster=@($hp|Group-Object Actor|% {$first=$_.Group[0];$range=$_.Group|Measure-Object HP -Minimum -Maximum;@{Actor=$first.Actor;Team=$first.Team;Ai=$first.Ai;MinimumHP=$range.Minimum;MaximumHP=$range.Maximum}})
$hostAction=$null
if($idx.Rest){
 $action=Read $idx.Rest Host
 $nativePersonal=if($before.Battle.Personal){$before.Battle.Personal|ConvertFrom-Json}
 $owner=if($nativePersonal){$nativePersonal.InstanceId}else{@($roster|Where-Object {$_.Team -eq 0 -and $_.Ai -eq 0})[0].Actor}
 $beforeAction=Read $idx.HostTurn Host
 $actionWindow=@($trace|Where-Object {$_.kind -ceq 'cast' -and $_.details.actor -eq $owner -and [datetime]$_.utc -gt [datetime]$beforeAction.Utc -and [datetime]$_.utc -le [datetime]$action.Utc})
 $hostAction=@{HostAutoChecked=$action.Battle.HostAutoChecked;Role='Host';Actor=$owner;NativeCastsInRequestWindow=$actionWindow.Count;Frame=$action.Frame;UTC=$action.Utc;RequestAccepted=$action.Battle.RestSelected}
}
$trial=$null
if($idx.Trial){$v=Read $idx.Trial Host;$trial=$v.Battle.LastTrial|ConvertFrom-Json}
$volunteered=$null
if($idx.Donor){$v=Read $idx.Donor Host;$u=Read $idx.Donor Join;$actual=$u.Battle.Personal|ConvertFrom-Json
 $volunteered=@{HostReceived=$v.Battle.VolunteerDescriptor;JoinNative=$actual.Descriptor;ExactMatch=($actual.Descriptor -and $actual.Descriptor -ceq $v.Battle.VolunteerDescriptor)}}
$joinAction=$null
if($idx.Confirmed){
 $offer=Read $idx.Offer Host;$sent=Read $idx.JoinRest Join;$result=Read $idx.Confirmed Host;$accepted=Read $idx.Confirmed Join
 $h=$result.Battle.ActionGate|ConvertFrom-Json;$j=$accepted.Battle.ActionGate|ConvertFrom-Json
 $choice=@($offer.Battle.StockButtons|Where-Object {$_.Name -ceq 'BattleExit_Wait' -and $_.Enabled -and $_.Interactable})
 $nativeWidget=$choice.Count -eq 1 -and $h.Widget -ceq 'BattleExit_Wait' -and $h.Handler -cin 'OnRestButton','OnWaitButton' -and (
     ($h.Action -ceq 'Wait' -and $h.NativeActionType -eq 2) -or
     ($h.Action -ceq 'Rest' -and $h.NativeActionType -eq 1))
 if($trial.Status -cne 'ATTACHED_BOUNDED_MATCH' -or !$volunteered.ExactMatch -or $h.State -cne 'Confirmed' -or $j.State -cne 'Confirmed' -or
   !$h.Ticket -or $h.Ticket -cne $j.Ticket -or ([guid]$h.Encounter).ToString('N') -cne $enc -or
   $h.NativeRequests -ne 1 -or !$h.SawCast -or !$h.Event -or !$h.Bound -or $h.Error -or $j.Error -or
   !$nativeWidget -or $null -eq $h.NativeActionType -or $null -ne $h.NativeSkill -or
   $h.Suppressed.OnRestButton -ne 1 -or $h.Suppressed.OnMoveButton -ne 1 -or $h.Suppressed.OnWaitButton -ne 1){throw 'Unproven Join action'}
 $casts=@($trace|Where-Object {$_.kind -ceq 'cast' -and $_.details.actor -eq $trial.LocalActorId -and
   [datetime]$_.utc -gt [datetime]$offer.Utc -and [datetime]$_.utc -le [datetime]$result.Utc})
 if($casts.Count -ne 1){throw 'The native cast trace does not bind one action to the actual temporary actor'}
 $joinAction=@{Role='Join';Action=$h.Action;NativeActionType=$h.NativeActionType;Handler=$h.Handler;Widget=$h.Widget;Actor=$trial.LocalActorId;Ticket=$h.Ticket;NativeEvent=$h.Event;SuppressedHostInputs=$h.Suppressed;NativeCasts=$casts.Count;RequestedAt=$sent.Utc;ObservedButtons=$offer.Battle.StockButtons}
}
$finish=$null
if($idx.Abandon){
 $selected=Read $idx.Abandon Host
 $lastGate=$last.Battle.ActionGate|ConvertFrom-Json
 $allGuestCasts=@($trace|Where-Object {$_.kind -ceq 'cast' -and $_.details.actor -eq $trial.LocalActorId})
 if(!$selected.Battle.AbandonSelected -or !$hostAction.HostAutoChecked -or !$lastGate.HostAutoChecked -or $lastGate.Suppressed.SetAutoBattle -lt 2 -or $idx.Auto -or $allGuestCasts.Count -ne 1){throw 'Manual termination or exclusive action count not established'}
 $finish=@{Widget='BattleExit_Surrender';HostRequested=$selected.Battle.AbandonSelected;Confirmed=$last.Battle.AbandonConfirmed;Prompt=$last.Battle.AbandonPrompt;WholeBattleGuestCasts=$allGuestCasts.Count;AutoAttemptsBlocked=$lastGate.Suppressed.SetAutoBattle}
}
$autoCasts=@()
if($idx.Auto){
 $prior=Read $idx.NextTurn Host
 $autoCasts=@($trace|Where-Object {$_.kind -ceq 'cast' -and [datetime]$_.utc -gt [datetime]$prior.Utc}|ForEach-Object {@{Actor=$_.details.actor;Utc=$_.utc}})
}
$evidence=[ordered]@{
 Candidate=$CandidateHash;Campaign=$before.Campaign;Encounter=$enc;HostPID=$before.PID;JoinPID=$other.PID;Before=$idx.Before;Final=$FinalPair
 NativeBattleStarts=@{Host=$ent.Count;Join=@($remoteTrace|? kind -ceq 'battle-start').Count};NativeRoster=$roster
 DistinctNativeTurns=@($nativeStates|? {$null -ne $_.turn}|% turn|Select -Unique)
 NativeMoves=@($trace|? kind -ceq 'move').Count;NativeCasts=@($trace|? kind -ceq 'cast').Count;NativeDamageEvents=@($trace|? kind -ceq 'damage').Count
 HostRestRequested=($idx.Rest -and (Read $idx.Rest Host).Battle.RestSelected)
 HostAction=$hostAction;Volunteered=$volunteered;TransientAlly=$trial;TrialError=$idx.TrialFailure;StockAutoCompletionCasts=$autoCasts
 NativeSamples=$states.Count;ExactlyMatchedJoinSamples=$applied.Count;RemoteAgreesOnNativeOutcome=$sameOutcome;FinalClosedMessages=$closed.Count;NativeOutcome=@($complete|% details)
 StockStoryStart=@($trace|? kind -ceq 'story-start-battle').Count;StockStoryEnd=@($trace|? kind -ceq 'story-common-battle-end').Count
 NativeReturn=@{Host=($last.Native.Map -eq 20310 -and $last.Native.Control -and !$last.Native.Dialogue);Join=($peer.Native.Map -eq 20310 -and $peer.Native.Control -and !$peer.Native.Dialogue)}
 Personal=@{Host=(Personal $before $last);Join=(Personal $other $peer)}
 HostManualFinish=$finish;JoinAction=$joinAction;VerifiedIndependentJoinCombatAction=($null -ne $joinAction)
 ProvenSharedNativeBattle=($null -ne $joinAction -and $hostAction.NativeCastsInRequestWindow -eq 1 -and $applied.Count -gt 0 -and $sameOutcome)
}
$evidence|ConvertTo-Json -Depth 8|Set-Content "$b/battle100-duel-verdict.json" -Encoding UTF8
"Recorded $($states.Count) native Host states and $($applied.Count) exact Join matches. Host outcome agreement: $sameOutcome."
