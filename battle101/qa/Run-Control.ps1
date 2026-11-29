param([Parameter(Mandatory)][string]$Run,[ValidateSet('Win','Lose')][string]$Outcome)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results";$c="$r/control"
$send="$m/battle100/qa/Send100.ps1";$step="$m/playable98/qa/Step-Lab.ps1"
$file="$b/battle101-solo-$Outcome.json"
if(!(Test-Path "$c/battle101-single.flag") -or (Test-Path $file)){throw 'Fresh single-player control required'}
$e=[ordered]@{Expected=$Outcome;Status='RUNNING';Interface='native';CoopPilotEnabled=$false;Date=[datetime]::UtcNow.ToString('o')}
function Record{$e|ConvertTo-Json -Depth 7|Set-Content $file -Encoding UTF8}
function Step($line){& $send -Run $r -Lines $line -Wait}
function Read($tag){Get-Content "$b/npc99-$tag-Host/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json}
function Need($ok,$why){if(!$ok){throw $why}}
function PauseFor($key,$predicate){
 for($i=0;$i -lt 7;$i++){
    $tag=Step 'Host npc99 observe';$a=Read $tag
    Need ($a.PID -eq $e.PID -and $a.Battle.Solo.GameProcesses -eq 1 -and !$a.Battle.Solo.EnabledPilot -and !$a.Battle.Ready) 'Non-solo runtime'
    if(&$predicate $a $tag){$e[$key]=$tag;Record;return $tag}
 }
 throw "Missing single-player evidence for $key"
}
try{
 $e.Restart=Step 'Host restart';Record
 $e.Load=& $step -Run $r -HostAction load;Record
 $e.Seed=Step 'Host npc99 observe'
 $seed=Read $e.Seed;$e.PID=$seed.PID
 Need ($seed.Native.Map -eq 1301 -and $seed.Native.Control -and $seed.Battle.Solo.GameProcesses -eq 1 -and
       !$seed.Battle.Solo.EnabledPilot -and !$seed.Battle.Ready) 'Expected native temple and one controllable player'
 $e.Travel=Step 'Host npc99 enter_20310';Record
 $null=PauseFor Before {param($a,$tag) $a.Native.Map -eq 20310 -and $a.Native.Control}
 $e.Start=Step 'Host npc99 duel';Record
 $null=PauseFor NativeTurn {param($a,$tag)
    if(!$a.Battle.HostState){return $false}
    $state=$a.Battle.HostState|ConvertFrom-Json
    $state.actors.Count -eq 2 -and $state.turn -eq 100401 -and $state.control -in 0,1
 }
 $e.Wait=Step 'Host npc99 rest';Record
 $null=PauseFor VoluntaryFinish {param($a,$tag)
    if(!$a.Battle.HostState){return $false}
    $state=$a.Battle.HostState|ConvertFrom-Json
    $state.actors.Count -eq 2 -and $state.turn -eq 100401 -and $state.control -in 0,1
 }
 $e.Finish=if($Outcome -ceq 'Win'){Step 'Host npc99 auto'}else{Step 'Host npc99 abandon'};Record
 $tag=PauseFor Result {param($a,$tag)
    $rows=Get-Content "$b/npc99-$tag-Host/battle100.ndjson"|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $e.PID}
    @($rows|Where-Object {$_.kind -ceq 'battle-complete' -and $_.details -ceq $Outcome}).Count -eq 1 -and
        ($Outcome -ceq 'Lose' -or ($a.Native.Control -and $a.Native.Map -eq 20310))
 }
 $end=Read $tag;$before=Read $e.Before
 $e.Map=$end.Native.Map;$e.Control=$end.Native.Control;$e.AbandonConfirmed=$end.Battle.AbandonConfirmed
 $events=@(Get-Content "$b/npc99-$tag-Host/battle100.ndjson"|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $e.PID})
 Need (@($events|Where-Object kind -ceq 'battle-start').Count -eq 1) 'Multiple control encounters'
 $s=@($events|Where-Object kind -ceq 'state'|ForEach-Object {$_.details|ConvertFrom-Json})
 Need ($s.Count -gt 1 -and !@($s|Where-Object {$_.actors.Count -ne 2}).Count) 'Unexpected combatants'
 $e.NativeOutcome=$Outcome;$e.NativeStates=$s.Count
 $e.NativeStoryEnd=@($events|Where-Object kind -ceq 'story-common-battle-end').Count
 $e.NativeDamage=@($events|Where-Object kind -ceq 'damage'|ForEach-Object details)
 $graphsA=($before.Battle.Personal|ConvertFrom-Json).Objectives
 $graphsZ=($end.Battle.Personal|ConvertFrom-Json).Objectives
 $e.NewGraphs=@($graphsZ.psobject.Properties.Name|Where-Object {$_ -cnotin $graphsA.psobject.Properties.Name})
 $e.Pills=@($before.Native.Pills,$end.Native.Pills)
 $e.SectChanged=$before.Personal.FactionDigest -cne $end.Personal.FactionDigest
 $e.RelationshipsChanged=$before.Personal.RelationDigest -cne $end.Personal.RelationDigest
 if($Outcome -ceq 'Win'){Need ($e.NativeDamage.Count -gt 0 -and $e.Control -and $e.Map -eq 20310) 'Unproven ordinary victory'}
 else{Need ($e.AbandonConfirmed -and !$e.Control -and $e.NewGraphs -ccontains 'dead') 'Unproven ordinary defeat'}
 $e.Status='PASS';Record
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Record;throw}
