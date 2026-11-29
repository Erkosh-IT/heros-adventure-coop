param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Index)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
$i=Get-Content $Index -Raw|ConvertFrom-Json
if(!$i.Before -or !$i.After -or !$i.Encounter){throw 'Battle start, native return and identity required'}
function Stage($tag,$role){Get-Content "$b/npc99-$tag-$role/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
$report=[ordered]@{Encounter=$i.Encounter;Core=$i.Core;Pilot=$i.Pilot}
foreach($role in 'Host','Join'){
 $a=Stage $i.Before $role;$z=Stage $i.After $role
 if($a.PID -ne $z.PID -or $a.PID -ne $i.($role+'PID') -or $z.Candidate -cne $i.Core -or !$a.Native.Control -or !$z.Native.Control){throw "Missing stable $role reads"}
 $x=$a.Battle.Personal|ConvertFrom-Json;$y=$z.Battle.Personal|ConvertFrom-Json
 if($y.InstanceId -ne $x.InstanceId -or $z.Native.Pills -ne $a.Native.Pills -or $a.Personal.FactionDigest -cne $z.Personal.FactionDigest){throw "$role personal state changed"}
 $names=@($x.Objectives.psobject.Properties.Name)+@($y.Objectives.psobject.Properties.Name)|Sort-Object -Unique
 $changed=@(foreach($k in $names){if(($x.Objectives.$k|ConvertTo-Json -Compress -Depth 8) -cne ($y.Objectives.$k|ConvertTo-Json -Compress -Depth 8)){[pscustomobject]@{Graph=$k;Before=$x.Objectives.$k;After=$y.Objectives.$k}}})
 $report[$role]=[ordered]@{Pid=$z.PID;Pills=@($a.Native.Pills,$z.Native.Pills);FactionStable=$true;RelationshipStable=$a.Personal.RelationDigest -ceq $z.Personal.RelationDigest;PersonalGraphsChanged=$changed;Before=$i.Before;After=$i.After}
 if($role -ceq 'Host'){
  $clean=$z.Battle.LastTrial|ConvertFrom-Json
  if(!$clean -or $null -eq $clean.Registered -or $clean.Registered -or $clean.RegistryBefore -le 0 -or $clean.Registry -ne $clean.RegistryBefore -or $clean.Counter -ne $clean.CounterBefore -or $clean.Party -ne $clean.PartyBefore){throw 'Temporary actor registry/party cleanup not demonstrated'}
  $report.Cleanup=$clean
 }
 $frames=@(Get-ChildItem "$b/npc99-$($i.After)-$role" -Filter "battle101-$($i.Policy)-$($z.PID)-*.json" |ForEach-Object {Get-Content $_.FullName -Encoding UTF8 -Raw|ConvertFrom-Json})
 if(!@($frames|Where-Object {$_.Stage -ceq 'action' -and [guid]$_.Encounter -eq [guid]$i.Encounter}).Count){throw "Missing $role action evidence"}
 $report[$role].Actions=@($frames|Where-Object Stage -ceq 'action'|Select-Object Frame,Choice)
}
$report|ConvertTo-Json -Depth 9|Set-Content "$b/battle101-progression-$($i.Encounter).json" -Encoding UTF8
