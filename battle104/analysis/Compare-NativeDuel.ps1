param([Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$b="$mod/build/thelastgame-dual-799fb9d257/results"
function ReadJson($path){Get-Content $path -Raw -Encoding UTF8|ConvertFrom-Json}
$win=ReadJson "$b/battle101-solo-Win.json"
$a=ReadJson "$b/npc99-$($win.Before)-Host/readback.json"
$z=ReadJson "$b/npc99-$($win.Result)-Host/readback.json"
if($win.Status -cne 'PASS' -or $win.Expected -cne 'Win' -or $win.PID -ne $a.PID -or $win.PID -ne $z.PID -or
   $z.Battle.Solo.GameProcesses -ne 1 -or $z.Battle.Solo.EnabledPilot -ne $false -or $z.Battle.Solo.LocalPID -ne $win.PID -or
   !$z.Native.Roaming -or !$z.Native.Control){throw 'Solo native control evidence missing'}
$prior=$a.Battle.Personal|ConvertFrom-Json
$post=$z.Battle.Personal|ConvertFrom-Json
$records=Get-Content "$b/npc99-$($win.Result)-Host/battle100.ndjson" -Encoding UTF8 |
    ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $win.PID}
$victories=@($records|Where-Object {$_.kind -ceq 'battle-complete' -and $_.details -ceq 'Win'})
if($victories.Count -ne 1){throw 'Ambiguous solo outcome'}
$states=@($records|Where-Object {$_.encounter -ceq $victories[0].encounter -and $_.kind -ceq 'state'}|
    ForEach-Object {$_.details|ConvertFrom-Json})
function FighterEP($state){
    foreach($actor in $state.actors){if($actor[0] -eq $prior.InstanceId){return $actor[8]}}
    throw 'Solo player missing from native roster'
}
$start=FighterEP $states[0]
$won=@($states|Where-Object outcome -ceq 'Win')
$final=FighterEP $won[-1]
if($prior.InstanceId -ne $post.InstanceId -or $prior.CurEp -ne $start -or $final -ge $start -or $post.CurEp -ne $start){throw 'Solo control does not demonstrate a transient EP decrease'}
$graph=@('B1000-2','R20063-1'|ForEach-Object {
    [ordered]@{ID=$_;Before=$prior.Objectives.$_;After=$post.Objectives.$_}
})
$loss=ReadJson "$b/battle101-solo-Lose.json"
if($loss.CoopPilotEnabled -ne $false -or $loss.Status -cne 'PASS' -or $loss.NativeOutcome -cne 'Lose' -or
    @($loss.NewGraphs) -cnotcontains 'R20063-1'){throw 'Missing native loss graph control'}
[ordered]@{Status='PASS';PilotEnabled=$false;Source="$b/battle101-solo-Win.json";PID=$win.PID;Encounter=$victories[0].encounter;
    PersonalEPBefore=$prior.CurEp;BattleEPBefore=$start;BattleEPAtWin=$final;PersonalEPAfter=$post.CurEp;Graphs=$graph;
    SoloLossNewGraphs=$loss.NewGraphs;SoloLossSource="$b/battle101-solo-Lose.json"}|
    ConvertTo-Json -Depth 5|Set-Content $OutputFile -Encoding UTF8
