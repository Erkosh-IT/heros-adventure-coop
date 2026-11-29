param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$c="$r/control"
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$r/results/done.txt") -or !(Test-Path "$c/ui-pins.json")){throw 'Dedicated UI lab required'}
Copy-Item "$PSScriptRoot/Guest-Resize.ps1" $c -Force
$path="$c/Guest-Npc99.ps1";$guest=[IO.File]::ReadAllText($path)
if(!$guest.Contains('ui-small')){
 $guest=$guest.Replace('settle|install','ui-small|ui-restore|settle|install')
 $anchor='  if($Action -ceq ''stashkey''){'
 if(!$guest.Contains($anchor)){throw 'No guest keyboard branch'}
 $guest=$guest.Replace($anchor,'  if($Action -in ''ui-small'',''ui-restore''){& "$PSScriptRoot/Guest-Resize.ps1" -Role $Role -Size $Action.Substring(3);return}'+[Environment]::NewLine+$anchor)
 [IO.File]::WriteAllText($path,$guest,[Text.UTF8Encoding]::new($true))
}
$send=[IO.File]::ReadAllText("$m/battle102/qa/Send102.ps1").Replace('learn102|residents','ui-small|ui-restore|learn102|residents').Replace('$PSScriptRoot/../../',"$m/")
[IO.File]::WriteAllText("$r/ui-send.ps1",$send)
