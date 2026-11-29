param([Parameter(Mandatory)][string]$Run,[switch]$Loaded)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$m=(Resolve-Path "$PSScriptRoot/../..").Path
$pin=Get-Content "$r/control/battle100-pilot.json" -Raw|ConvertFrom-Json
$index="$b/battle104-$($pin.Pilot.Substring(0,8))-skill.json"
if((Test-Path $index) -or (Test-Path "$b/done.txt")){throw 'Fresh candidate trial required'}
$e=[ordered]@{Status='RUNNING';Core=$pin.Candidate;Pilot=$pin.Pilot;Target=20841;Skills=@(40201,40202)}
function Save{$e|ConvertTo-Json -Depth 6|Set-Content -Encoding UTF8 $index}
function Step([string]$line){& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $line -Wait}
function Read($t,$role){Get-Content "$b/npc99-$t-$role/readback.json" -Raw -Encoding UTF8 |ConvertFrom-Json}
function Require($v,$why){if(!$v){throw $why}}
function PairUntil($key,$check,$attempts=4){
 for($i=0;$i -lt $attempts;$i++){
    $t=Step 'Host npc99 pair';$h=Read $t Host;$j=Read $t Join
    Require ($h.PID -eq $e.HostPID -and $j.PID -eq $e.JoinPID) 'Unexpected process change'
    if($h.Battle.Driver.Error -or $j.Battle.Driver.Error){throw "Native skill driver stopped at $t $($h.Battle.Driver.Error) $($j.Battle.Driver.Error)"}
    if(&$check $h $j){$e[$key]=$t;Save;return}
 };throw "No verified $key within $attempts paired observations"
}
try{
 if(!$Loaded){
   $e.Started=Step 'Host restart,Join restart'
   $e.Load=Step 'Host npc99 twoloadshop'
 }
 $e.Seed=Step 'Host npc99 pair';$h=Read $e.Seed Host;$j=Read $e.Seed Join
 $e.HostPID=$h.PID;$e.JoinPID=$j.PID;Save
 Require ($h.PID -ne $j.PID -and $h.Native.Map -eq 20310 -and $j.Native.Map -eq 20310 -and
    $h.Native.Control -and $j.Native.Control -and @($h.Battle.DonorSkill.Skills|Where-Object Id -eq 40202).Count -eq 0 -and
    @($j.Battle.DonorSkill.Skills|Where-Object {$_.Id -eq 40202 -and $_.Level -eq 2}).Count -eq 1 -and
    !$j.Battle.DonorSkill.Invoked -and $h.Battle.ExternalPilot -and $j.Battle.ExternalPilot) 'Freshly loaded Join donor or controls absent'
  $e.Travel=Step 'Host npc99 twophysician'
 PairUntil Before {param($a,$p) $a.Native.Map -eq 20507 -and $p.Native.Map -eq 20507 -and $a.Native.Control -and $p.Native.Control}
 Save
 $e.Start=Step 'Host npc99 duel'
 PairUntil Invited {param($a,$p) $a.Battle.HostState -and $p.Battle.Invitation -and [guid]$p.Battle.Invitation -ne [guid]::Empty}
 $e.Consent=Step 'Join npc99 consent';$e.Volunteer=Step 'Join npc99 volunteer,Host npc99 observe';Save
 $e.Trial=Step 'Host npc99 trial'
 $a=Read $e.Trial Host;$trial=$a.Battle.LastTrial|ConvertFrom-Json
 Require ($trial.LocalActorId -eq -1 -and !$trial.isAI -and $trial.ProjectedSkill -eq 40202) "Learned fighter unproven at $($e.Trial)"
 $e.Encounter=($a.Battle.ActionGate|ConvertFrom-Json).Encounter;Save
 PairUntil Attached {param($a,$p) $p.Battle.RemoteState -and ($p.Battle.RemoteState|ConvertFrom-Json).actors.Count -eq 3 -and $p.Battle.JoinPanel.Visible}
 $route=(Read $e.Attached Host).Battle.Driver.Route
 Require ($route.Target -eq $e.Target -and $route.Cells.Count -gt 4) 'Missing same-encounter native grid'
 $route|Add-Member NoteProperty Encounter $e.Encounter
 $route|ConvertTo-Json -Depth 5|Set-Content "$r/control/battle101-route-$(([guid]$e.Encounter).ToString('N')).json" -Encoding UTF8
 $e.Armed=Step 'Join npc99 gueststrike,Host npc99 gueststrike';Save
 PairUntil Finished {param($h,$j) $j.Battle.ClosedState -and ($j.Battle.ClosedState|ConvertFrom-Json).outcome -ceq 'Win' -and $h.Native.Control -and $j.Native.Control} 12
 $e.After=Step 'Host npc99 aftertrial,Host npc99 pair'
 Save
 $e.Shop=Step 'Host npc99 twoshop'
 $e.PreSave=Step 'Host npc99 pair'
 $e.Save=Step 'Host npc99 save_20310,Join npc99 save_20310'
 $e.Saved=Step 'Host wait 2000,Host npc99 pair'
 Save
 $e.Closed=Step 'Host close,Join close'
 $e.Restart=Step 'Host restart,Join restart'
 $e.LoadPost=Step 'Host npc99 twoloadshop'
 $e.Post=Step 'Host npc99 pair'
 $e.Status='CAPTURED';Save
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
& "$PSScriptRoot/Verify-Skill.ps1" -Run $r -Core $e.Core -Pilot $e.Pilot -OutputDirectory $b
