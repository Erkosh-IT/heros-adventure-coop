param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,
      [ValidateSet('Integration','Release')][string]$Tier='Integration')
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
[xml]$lab=Get-Content -Raw "$r/Dual.wsb"
if($lab.Configuration.Networking -cne 'Disable' -or $lab.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Wrong isolation'}
$b="$r/results"
$indexPath=if(Test-Path "$b/battle100-primary-index.json"){"$b/battle100-primary-index.json"}else{"$b/battle100-index.json"}
$index=Get-Content -Raw $indexPath|ConvertFrom-Json
if($index.Candidate -cne $Candidate -or !$index.Before){throw 'Missing run boundary for this core candidate'}
$boundary=@{}
$pins=@{}
$deployment=Get-Content -Raw "$r/control/battle100-pilot.json"|ConvertFrom-Json
if($deployment.Candidate -cne $Candidate -or $deployment.Pilot -cnotmatch '^[A-F0-9]{64}$'){throw 'Invalid paired deployment pin'}
$pilotPrefix=$deployment.Pilot.Substring(0,12)
foreach($role in 'Host','Join'){
    $boundary[$role]=Get-Content -Raw "$b/npc99-$($index.Before)-$role/readback.json"|ConvertFrom-Json
    $pins[$role]=Get-Content -Raw "$b/battle100-$role-$pilotPrefix-installed.json"|ConvertFrom-Json
    if($boundary[$role].Role -cne $role -or $pins[$role].Role -cne $role -or $pins[$role].Candidate -cne $Candidate){throw "Wrong installation or run boundary for $role"}
}
if($pins.Host.Pilot -cne $deployment.Pilot -or $pins.Host.Pilot -cne $pins.Join.Pilot){throw 'Paired combat pilot pins disagree'}
$matched=[Collections.Generic.List[object]]::new()
foreach($dir in Get-ChildItem $b -Directory -Filter 'npc99-*-Join' | Sort-Object Name){
    $tag=$dir.Name.Split('-')[1]
    $hostDir="$b/npc99-$tag-Host"
    $joinReadback=Join-Path $dir.FullName 'readback.json'
    if(!(Test-Path "$hostDir/readback.json") -or !(Test-Path $joinReadback)){continue}
    $h=Get-Content -Raw "$hostDir/readback.json"|ConvertFrom-Json
    $j=Get-Content -Raw $joinReadback|ConvertFrom-Json
    if($h.Candidate -cne $Candidate -or $j.Candidate -cne $Candidate -or $h.Role -cne 'Host' -or $j.Role -cne 'Join' -or $h.PID -le 0 -or $j.PID -le 0 -or $h.PID -eq $j.PID -or $h.Campaign -cne $j.Campaign){continue}
    if($h.PID -ne $boundary.Host.PID -or $j.PID -ne $boundary.Join.PID -or [datetime]$h.Utc -lt [datetime]$boundary.Host.Utc){continue}
    if(!$j.Battle.RemoteState -or !(Test-Path "$hostDir/battle100.ndjson")){continue}
    $encounter=[Guid]::Parse($j.Battle.Invitation)
    if($encounter -eq [Guid]::Empty){continue}
    $state=$j.Battle.RemoteState|ConvertFrom-Json
    if($state.actors.Count -lt 2 -or $null -eq $state.map){continue}
    $evidence=@(Get-Content "$hostDir/battle100.ndjson" | ForEach-Object {$_|ConvertFrom-Json} |
        Where-Object {$_.pid -eq $h.PID -and $_.kind -ceq 'state' -and $_.encounter -eq $encounter.ToString() -and $_.details -ceq $j.Battle.RemoteState})
    if(!$evidence.Count){continue}
    $matched.Add([ordered]@{Stage=$tag;HostPID=$h.PID;JoinPID=$j.PID;Encounter=$encounter.ToString();Actors=$state.actors.Count;Turn=$state.turn})
}
if(!$matched.Count){throw 'No authenticated Join snapshot matches a native trace from the paired Host encounter.'}
Write-Host "PASS battle observation matched $($matched.Count) paired capture(s)"
# Require the installed gameplay companion and two independent signed-channel readbacks.
# Provider state is cross-checked against both the native roster and the native cast trace.
foreach($match in $matched){
    $stage=$match.Stage
    $h=Get-Content -Raw "$b/npc99-$stage-Host/readback.json"|ConvertFrom-Json
    $j=Get-Content -Raw "$b/npc99-$stage-Join/readback.json"|ConvertFrom-Json
    if(!$h.Battle.ExternalPilot -or !$j.Battle.ExternalPilot -or !$h.Battle.LastTrial -or !$h.Battle.ActionGate -or !$j.Battle.ActionGate){continue}
    $actor=$h.Battle.LastTrial|ConvertFrom-Json
    if($actor.Status -cne 'ATTACHED_BOUNDED_MATCH' -or $actor.LocalActorId -ne -1 -or $actor.Count -ne 3 -or $actor.isAI -or
        $actor.Team -cne 'Player' -or !$actor.Matched -or $actor.Matched -cne $h.Battle.VolunteerLoadout -or $actor.DonorDescriptor -cne $h.Battle.VolunteerDescriptor){continue}
    $owner=$h.Battle.ActionGate|ConvertFrom-Json
    $guest=$j.Battle.ActionGate|ConvertFrom-Json
    $stock=($owner.Widget -ceq 'BattleExit_Wait' -and
        (($owner.Action -ceq 'Wait' -and $owner.NativeActionType -eq 2 -and $owner.Handler -ceq 'OnWaitButton') -or
         ($owner.Action -ceq 'Rest' -and $owner.NativeActionType -eq 1 -and $owner.Handler -ceq 'OnRestButton')))
    if(!$owner.Host -or $guest.Host -or $owner.State -cne 'Confirmed' -or $guest.State -cne 'Confirmed' -or
        !$owner.Ticket -or $owner.Ticket -cne $guest.Ticket -or ([guid]$owner.Encounter) -ne ([guid]$match.Encounter) -or ([guid]$guest.Encounter) -ne ([guid]$owner.Encounter) -or
        $owner.NativeRequests -ne 1 -or !$owner.SawCast -or $owner.Event -eq 0 -or $owner.Bound -eq 0 -or
        $owner.Error -or $guest.Error -or !$stock -or $null -ne $owner.NativeSkill -or $owner.Suppressed.OnRestButton -lt 1 -or $owner.Suppressed.OnMoveButton -lt 1 -or $owner.Suppressed.OnWaitButton -lt 1){continue}
    $events=Get-Content "$b/npc99-$stage-Host/battle100.ndjson"|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.encounter -eq $match.Encounter -and $_.pid -eq $h.PID}
    $guestCast=@($events|Where-Object {$_.kind -ceq 'cast' -and $_.details.actor -eq $actor.LocalActorId})
    $protagonist=($h.Battle.Personal|ConvertFrom-Json).InstanceId
    $hostCast=@($events|Where-Object {$_.kind -ceq 'cast' -and $_.details.actor -eq $protagonist})
    if(!$h.Battle.RestSelected -or !$hostCast.Count -or !$guestCast.Count){continue}
    Write-Host 'PASS two independent native actors, Host action, Join authenticated stock button action and rejected Host inputs'
    if($Tier -eq 'Integration'){return}
    if(!$owner.HostAutoChecked -or $owner.Suppressed.SetAutoBattle -lt 2 -or $index.Auto){throw 'A bound fighter requires native Host and team auto modes to stay disabled'}
    $verdictPath=if(Test-Path "$b/battle100-primary-verdict.json"){"$b/battle100-primary-verdict.json"}else{"$b/battle100-duel-verdict.json"}
    $verdict=Get-Content -Raw $verdictPath|ConvertFrom-Json
    if($verdict.Candidate -cne $Candidate -or ([guid]$verdict.Encounter) -ne ([guid]$match.Encounter) -or !$verdict.ProvenSharedNativeBattle -or !$verdict.RemoteAgreesOnNativeOutcome -or
       !$verdict.NativeReturn.Host -or !$verdict.NativeReturn.Join -or $verdict.NativeBattleStarts.Host -ne 1){throw 'Release requires one agreed native outcome and both players back in roaming'}
    $reconnect=Get-Content -Raw "$b/battle100-reconnect-verdict.json"|ConvertFrom-Json
    $jreg=Get-Content -Raw "$b/regression99-verdict.json"|ConvertFrom-Json
    $after=Get-Content -Raw "$b/battle100-postbattle-verdict.json"|ConvertFrom-Json
    $objectives=Get-Content -Raw "$b/battle100-objectives-$($verdict.Before)-$($verdict.Final).json"|ConvertFrom-Json
    if($reconnect.Status -cne 'PASS' -or $reconnect.Core -cne $Candidate -or ([guid]$reconnect.Encounter) -eq ([guid]$match.Encounter) -or
       $reconnect.OriginalJoin -eq $reconnect.NewJoin -or $reconnect.NativeRequestsAfterReconnect -ne 0 -or $reconnect.FinalActionState -cne 'Held'){throw 'Missing live reconnect and held-action evidence'}
    if($after.Status -cne 'PASS' -or $jreg.Status -cne 'PASS' -or $jreg.Candidate -cne $Candidate -or $after.Candidate -cne $Candidate -or
       $jreg.HostPills -ne 1 -or $jreg.JoinPills -ne 2 -or $jreg.Stash -ne 1 -or $jreg.SavedDialogueSlots -ne 32 -or
       !$after.Movement -or $after.Greetings.Host.PID -le 0 -or $after.Greetings.Join.PID -le 0 -or $after.Greetings.Host.PID -eq $after.Greetings.Join.PID){throw 'Missing postbattle gameplay regressions'}
    foreach($who in 'Host','Join'){
        $roaming=Get-Content -Raw "$b/npc99-$($after.Tag)-$who/readback.json"|ConvertFrom-Json
        if($roaming.Role -cne $who -or $roaming.Candidate -cne $Candidate -or $roaming.PID -ne $after.Greetings.$who.PID -or $roaming.Native.Target.Id -ne 20047){throw "Wrong roaming regression evidence for $who"}
        $profile=$objectives.Profiles.$who
        if($objectives.Candidate -cne $Candidate -or !$profile -or $profile.PID -ne $boundary[$who].PID -or
           $profile.FactionChanged -or $profile.RelationshipChanged -or $profile.TagsChanged -or
           $profile.Pills.Count -ne 2 -or $profile.Pills[0] -ne $profile.Pills[1]){throw "Missing or changed personal state for $who"}
    }
    if((Get-Content "$b/done.txt" -Raw).Trim() -cne 'finished'){throw 'Missing clean lab completion'}
    Write-Host 'PASS agreed battle outcome, native return, personal state, peer loss and gameplay regression suite'
    return
}
throw "$Tier cooperative combat acceptance unmet: missing a distinct native Join participant and verified action by each owner."
