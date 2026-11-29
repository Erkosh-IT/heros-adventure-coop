param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$q=$PSScriptRoot;$m=(Resolve-Path "$q/../..").Path;$r=(Resolve-Path $Run).Path;$c="$r/control"
if((Split-Path $r) -cne "$m\build" -or !(Test-Path "$c/ui-pins.json") -or (Test-Path "$r/results/events.txt")){throw 'Unstarted staged UI lab required'}
& "$q/Build-Observer.ps1"|Out-Host
$name='HerosAdventureCoop.QA.NpcActions.dll';$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if((Get-FileHash "$c/npc99/$name").Hash -cne $cfg.Observer){throw 'Unknown observer'}
Copy-Item "$q/bin/$name" "$c/npc99/$name" -Force
$cfg.Observer=(Get-FileHash "$c/npc99/$name").Hash
foreach($f in 'npc99.json','qa98.json'){$cfg|ConvertTo-Json|Set-Content "$c/$f" -Encoding ASCII}
$p=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json;$p.Observer=$cfg.Observer;$p|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
