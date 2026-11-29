param([Parameter(Mandatory)][string]$Run,[ValidateSet('gueststrike','hoststrike','bothstrike')][string]$Policy='gueststrike',[switch]$AlreadyLoaded,[ValidateSet(20310,20507,2250)][int]$Map=20310,[ValidatePattern('^\d{3}$')][string]$PriorResidents)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results";$c="$r/control";$send="$PSScriptRoot/Send101.ps1"
$pin=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json
$out="$b/battle101-$($pin.Pilot.Substring(0,8))-$Policy.json"
if((Test-Path $out) -or (Test-Path "$c/battle101-single.flag") -or (Test-Path "$b/done.txt")){throw 'A fresh running cooperative trial is required'}
$e=[ordered]@{Status='RUNNING';Policy=$Policy;Pilot=$pin.Pilot;Core=$pin.Candidate}
function Record{$e|ConvertTo-Json -Depth 8|Set-Content $out -Encoding UTF8}
function Step($line){& $send -Run $r -Lines $line -Wait}
function Read($tag,$role){Get-Content "$b/npc99-$tag-$role/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json}
function Need($ok,$why){if(!$ok){throw $why}}
function Until($key,$predicate,$attempts=8){
 for($i=0;$i -lt $attempts;$i++){
    $tag=Step 'Host npc99 pair';$h=Read $tag Host;$j=Read $tag Join
    Need ($h.PID -eq $e.HostPID -and $j.PID -eq $e.JoinPID -and $h.Candidate -ceq $pin.Candidate -and $j.Candidate -ceq $pin.Candidate) 'Paired identity changed'
    if($h.Battle.Driver.Error -or $j.Battle.Driver.Error){throw "Native action pilot stopped at ${tag}: $($h.Battle.Driver.Error) $($j.Battle.Driver.Error)"}
    if(&$predicate $h $j $tag){$e[$key]=$tag;Record;return $tag}
 };throw "No proven $key after $attempts paired captures"
}
try{
 if(!$AlreadyLoaded){
    $e.Started=Step 'Host restart,Join restart'
    $e.Load=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
 }
 $e.Seed=Step 'Host npc99 pair';$h=Read $e.Seed Host;$j=Read $e.Seed Join
 $e.HostPID=$h.PID;$e.JoinPID=$j.PID
 Need ($h.PID -ne $j.PID -and $h.Native.Map -eq 1301 -and $j.Native.Map -eq 1301 -and $h.Native.Control -and $j.Native.Control -and
    $h.Battle.ExternalPilot -and $j.Battle.ExternalPilot) 'Expected two games at temple'
 if($PriorResidents){
   $proof=Read $PriorResidents Host
   Need ($proof.Candidate -ceq $pin.Candidate -and $proof.Native.Map -eq 1301 -and ($proof.Battle.Residents|ConvertFrom-Json).Count -gt 0) 'Unverified resident scan'
   $e.Residents=$PriorResidents
 }else{$e.Residents=Step 'Host npc99 residents'}
 Record
 $e.Map=$Map
 $e.Travel=if($Map -eq 20507){Step 'Host npc99 twophysician'}elseif($Map -eq 2250){Step 'Host npc99 twomanor'}else{Step 'Host npc99 twoshop'};Record
 $null=Until Before {param($a,$p,$tag)$a.Native.Map -eq $Map -and $p.Native.Map -eq $Map -and $a.Native.Control -and $p.Native.Control}
 if($Map -in 20507,2250){
   $resident=if($Map -eq 20507){20841}else{20741}
   foreach($role in 'Host','Join'){
     $original=Read $e.Seed $role;$arrived=Read $e.Before $role
     Need (!$arrived.Native.Story -and !$arrived.Native.Dialogue -and !$arrived.Native.Scenario -and
       $original.Native.Pills -eq $arrived.Native.Pills -and $original.Personal.GraphDigest -ceq $arrived.Personal.GraphDigest -and
       $original.Personal.TagDigest -ceq $arrived.Personal.TagDigest -and $original.Personal.FactionDigest -ceq $arrived.Personal.FactionDigest -and
       @($arrived.Native.Npcs|Where-Object {$_.Id -eq $resident -and $_.Template -eq $resident}).Count -eq 1) "Unexpected resident arrival state on $role"
   }
 }
 $e.Start=Step 'Host npc99 duel';Record
 $null=Until Invited {param($a,$p,$tag) $a.Battle.HostState -and $p.Battle.Invitation -and ([guid]$p.Battle.Invitation) -ne [guid]::Empty}
 $e.Consent=Step 'Join npc99 consent'
 $e.Volunteer=Step 'Join npc99 volunteer,Host npc99 observe';Record
 $bound=Read $e.Volunteer Host
 if(!$bound.Battle.VolunteerDescriptor){$null=Until Donor {param($a,$p,$tag) $a.Battle.VolunteerDescriptor -and $p.Battle.RemoteState}}
 $e.Trial=Step 'Host npc99 trial'
 $h=Read $e.Trial Host;$trial=$h.Battle.LastTrial|ConvertFrom-Json
 Need ($trial.Status -ceq 'ATTACHED_BOUNDED_MATCH' -and $trial.LocalActorId -eq -1 -and !$trial.isAI) 'Missing verified native fighter'
 $e.Encounter=($h.Battle.ActionGate|ConvertFrom-Json).Encounter
 $null=Until Joined {param($a,$p,$tag)
   $n=if($p.Battle.RemoteState){$p.Battle.RemoteState|ConvertFrom-Json}
   $n.actors.Count -eq 3 -and $p.Battle.JoinPanel.Visible -and $p.Battle.RemoteState -ceq $a.Battle.HostState
 }
 if($Map -eq 20507){
    $a=Read $e.Joined Host;$route=$a.Battle.Driver.Route
    if($route){
       Need ($route.Target -eq 20841 -and $route.Cells.Count -gt 4) 'No useful native physician grid'
       $route|Add-Member NoteProperty Encounter $e.Encounter
       $nav="$c/battle101-route-$(([guid]$e.Encounter).ToString('N')).json"
       $route|ConvertTo-Json -Depth 5|Set-Content $nav -Encoding UTF8
       [IO.File]::Copy($nav,"$b/battle101-route-$($e.Joined).json")
    }
 }
 $e.Armed=Step "Join npc99 $Policy,Host npc99 $Policy";Record
 $t=Until Victory {param($a,$p,$tag)
    $events=Get-Content "$b/npc99-$tag-Host/battle100.ndjson" |ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $a.PID -and $_.encounter -eq $e.Encounter -and $_.kind -ceq 'battle-complete'}
    if(@($events|Where-Object details -ceq 'Lose').Count){throw 'Native cooperative encounter ended in defeat'}
    @($events|Where-Object details -ceq 'Win').Count -eq 1
 } 12
 $null=Until Return {param($a,$p,$tag) $a.Native.Control -and $p.Native.Control -and $a.Native.Map -eq $Map -and $p.Native.Map -eq $Map -and !$a.Native.Dialogue -and !$p.Native.Dialogue }
 $e.After=Step 'Host npc99 aftertrial,Host npc99 pair'
 $e.Status='CAPTURED';Record
 & "$PSScriptRoot/Verify-Progression.ps1" -Run $r -Index $out
 & "$PSScriptRoot/../Verify-Victory.ps1" -Run $r -Core $pin.Candidate -Pilot $pin.Pilot -FinalPair $e.After -RequireBothHits:($Policy -eq 'bothstrike')
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Record;throw}
