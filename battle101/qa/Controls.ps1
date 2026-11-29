param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
$p=Get-Content "$r/results/battle101-panel-verdict.json" -Raw|ConvertFrom-Json
if($p.Status -cne 'PASS'){throw 'Panel run must have completed before replacing its observer'}
& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host close,Join close' -Wait
& "$PSScriptRoot/Change-Mode.ps1" -Run $r -Mode Single
& "$PSScriptRoot/Run-Control.ps1" -Run $r -Outcome Win
& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host close' -Wait
& "$PSScriptRoot/Run-Control.ps1" -Run $r -Outcome Lose
