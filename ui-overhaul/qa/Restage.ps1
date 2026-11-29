param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$Views,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$GameUi,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$ClosedStage,[ValidateSet('candidate','narrow-candidate','new-narrow-candidate')][string]$ProductDirectory='candidate')
$ErrorActionPreference='Stop'
$q=$PSScriptRoot;$m=(Resolve-Path "$q/../..").Path;$r=(Resolve-Path $Run).Path;$c="$r/control"
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$r/results/done.txt") -or !(Test-Path "$c/ui-pins.json")){throw 'Active UI lab required'}
$latest=Get-ChildItem "$r/commands" -Filter '???.txt' -File|Sort-Object Name|Select-Object -Last 1
if($latest.BaseName -cne $ClosedStage -or ((Get-Content $latest.FullName) -join ',') -cne 'Host close,Join close' -or (Get-Content "$r/results/$ClosedStage.status" -Raw).Trim() -cne 'OK'){throw 'Both clients must be closed'}
$new=[ordered]@{'HerosAdventureCoop.Views.dll'=$Views;'HerosAdventureCoop.GameUi.dll'=$GameUi}
foreach($k in $new.Keys){if((Get-FileHash "$m/build/ui-overhaul/$ProductDirectory/$k").Hash -cne $new[$k]){throw "Candidate differs: $k"}}
$prior=Get-Content "$c/ui-pins.json" -Raw|ConvertFrom-Json
$archive=[IO.Directory]::CreateDirectory("$r/prototypes/ui-$ClosedStage").FullName
foreach($k in $new.Keys){
 if((Get-FileHash "$c/npc99/$k").Hash -cne $prior.$k){throw "Staged pair changed: $k"}
 Copy-Item "$c/npc99/$k" "$archive/$k"
}
& "$q/Build-Observer.ps1"|Out-Host
$qa='HerosAdventureCoop.QA.NpcActions.dll'
foreach($f in 'ui-pins.json','npc99.json','qa98.json','Guest-InstallPilot.ps1','battle100-pilot.json'){Copy-Item "$c/$f" "$archive/$f"}
Copy-Item "$c/npc99/$qa" "$archive/$qa"
$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if((Get-FileHash "$archive/$qa").Hash -cne $cfg.Observer){throw 'Observer changed'}
Copy-Item "$q/bin/$qa" "$c/npc99/$qa" -Force
$cfg.Observer=(Get-FileHash "$c/npc99/$qa").Hash
foreach($f in 'npc99.json','qa98.json'){$cfg|ConvertTo-Json|Set-Content "$c/$f" -Encoding ASCII}
$pin=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json;$pin.Observer=$cfg.Observer
$pin|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
foreach($k in $new.Keys){Copy-Item "$m/build/ui-overhaul/$ProductDirectory/$k" "$c/npc99/$k" -Force}
$new|ConvertTo-Json|Set-Content "$c/ui-pins.json" -Encoding ASCII
$prior|ConvertTo-Json|Set-Content "$c/ui-previous.json" -Encoding ASCII
$script=[IO.File]::ReadAllText("$c/Guest-InstallPilot.ps1")
$anchor=' if(!(Test-Path $target)){[IO.File]::Copy($src,$target)}'
$update=@'
 if(Test-Path $target){
  $existing=(Get-FileHash $target).Hash;$previous=Get-Content "$PSScriptRoot/ui-previous.json" -Raw|ConvertFrom-Json
  if($existing -cne $ui.$name){
   if($existing -cne $previous.$name){throw 'Unrecognized installed UI'}
   [IO.File]::Copy($src,"$target.new")
   [IO.File]::Replace("$target.new",$target,"$target.$existing.bak")
  }
 }
'@
if(!$script.Contains($anchor)){throw 'Missing guarded install path'}
if(!$script.Contains('Unrecognized installed UI')){[IO.File]::WriteAllText("$c/Guest-InstallPilot.ps1",$script.Replace($anchor,$update+[Environment]::NewLine+$anchor))}
& "$m/battle102/qa/Send102.ps1" -Run $r -Lines 'Host npc99 install' -Wait
