param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Finished)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/SharedWin.ps1"
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results"
$e=Get-Content "$b/ui-battle.json" -Raw|ConvertFrom-Json
if(!(Test-UiSharedWin $b $Finished $e.Encounter)){throw 'Unmatched native terminal'}
$e|Add-Member NoteProperty Finished $Finished -Force
$tag=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines 'Host npc99 aftertrial,Host npc99 pair' -Wait
if(!(Test-UiSharedWin $b $tag $e.Encounter)){throw 'Lost post-victory native evidence'}
$e|Add-Member NoteProperty After $tag -Force;$e.Status='PASS'
$e|ConvertTo-Json -Depth 8|Set-Content "$b/ui-battle.json" -Encoding UTF8
