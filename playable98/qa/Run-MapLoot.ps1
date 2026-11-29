param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[Parameter(Mandatory)][string]$Walk)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$step="$PSScriptRoot/Step-Lab.ps1"
$before=Get-Content "$b/stash98-$Walk-Join/readback.json" -Raw|ConvertFrom-Json
if($before.Candidate -cne $CandidateHash -or $before.NativePills -ne 1){throw 'Need recovered Join before regressions'}
$plus=& $step -Run $r -HostClick plus -HostAction snapshot
$closed=& $step -Run $r -HostClick close -HostAction snapshot
$plusRead=Get-Content "$b/stash98-$plus-Host/readback.json" -Raw|ConvertFrom-Json
$closedRead=Get-Content "$b/stash98-$closed-Host/readback.json" -Raw|ConvertFrom-Json
if($plusRead.Panel.Quantity -ne 2 -or !$plusRead.Panel.Open -or $closedRead.Panel.Open -or $plusRead.NativePills -ne 1 -or $closedRead.Panel.Revision -ne 13){throw 'Actual game-window pointer controls did not update panel'}
$forest=& $step -Run $r -Stopped Join -JoinAction forest
$apart=& $step -Run $r -StartRole Join -JoinAction loadforest
$hostApart=& $step -Run $r -HostAction open
$h=Get-Content "$b/stash98-$hostApart-Host/BepInEx.log" -Raw;$j=Get-Content "$b/stash98-$apart-Join/BepInEx.log" -Raw
$last=[regex]::Matches($h,'CHARACTER (CREATED|CLEANED) gen=\d+ map=1301 object=-?\d+')|Select-Object -Last 1
if(!$last -or $last.Groups[1].Value -cne 'CLEANED' -or $j -notmatch 'NAVIGATOR LOAD stock=GameManager.LoadGame slot=Save0 map=1400' -or $j -notmatch 'map=1400 .*control=True' -or $j -match 'CHARACTER CREATED .*map=1400'){throw 'Different-map puppet cleanup not observed'}
$null=& $step -Run $r -Stopped Join -JoinAction temple
$back=& $step -Run $r -StartRole Join -JoinAction load
$byRole=& $step -Run $r -HostAction close -JoinAction close
$hh=Get-Content "$b/stash98-$byRole-Host/BepInEx.log" -Raw;$jj=Get-Content "$b/stash98-$byRole-Join/BepInEx.log" -Raw
foreach($l in $hh,$jj){$latest=[regex]::Matches($l,'CHARACTER (CREATED|CLEANED) gen=\d+ map=1301 object=-?\d+')|Select-Object -Last 1;if(!$latest -or $latest.Groups[1].Value -cne 'CREATED'){throw 'Missing recreated native character'}}
$null=& $step -Run $r -JoinAction search
$after=$null
for($i=0;$i -lt 3;$i++){
 $t=& $step -Run $r -HostAction open -JoinAction open
 $a=Get-Content "$b/stash98-$t-Host/readback.json" -Raw|ConvertFrom-Json;$q=Get-Content "$b/stash98-$t-Join/readback.json" -Raw|ConvertFrom-Json
 $log=Get-Content "$b/stash98-$t-Join/BepInEx.log" -Raw
 if($a.NativePills -eq 1 -and $q.NativePills -eq 3 -and $a.Panel.Revision -eq 13 -and $q.Panel.Revision -eq 13 -and $log -match 'building=11 .*exact=True picked=True pills=3'){$after=$t;break}
}
if(!$after){throw 'Native personal Join search did not leave Host and stash unchanged'}
@{Status='PASS';Candidate=$CandidateHash;Walk=$Walk;PointerPlus=$plus;PointerClose=$closed;ForestSwitch=$forest;Apart=$apart;HostApart=$hostApart;JoinReload=$back;Together=$byRole;JoinSearch=$after}|ConvertTo-Json|Set-Content "$b/maploot98-verdict.json" -Encoding UTF8
