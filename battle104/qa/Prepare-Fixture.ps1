param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path;$r=(Resolve-Path $Run).Path;$b="$r/results"
if(!(Test-Path "$r/control/await-product-pilot.flag") -or (Test-Path "$b/events.txt")){throw 'Freshly prepared offline Sandbox required'}
$core='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
$old='B6EBA4305ED57D3B5273532B645EA8471E0DA93ADF6F8917F4011DB2CF5B8633'
& "$PSScriptRoot/Stage.ps1" -Run $r -Pilot "$m/build/battle-0.10.1-b6eba430/HerosAdventureCoop.BattlePilot.dll" -PilotHash $old
& "$m/battle100/qa/Start-BattleLab.ps1" -Run $r -CandidateHash $core |Out-Host
function Step($name,$line){
 $tag=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $line -Wait
 $tag|Set-Content "$r/$name.txt" -Encoding ASCII
 $tag
}
$before=Step 'donor-before-tag' 'Host npc99 pair'
$after=Step 'donor-after-tag' 'Join npc99 learn102'
$v=Get-Content "$b/npc99-$after-Join/readback.json" -Raw|ConvertFrom-Json
if(!$v.Battle.DonorSkill.Invoked -or @($v.Battle.DonorSkill.Skills|Where-Object {$_.Id -eq 40202 -and $_.Level -eq 2}).Count -ne 1){throw 'Native personal acquisition not proven'}
$null=Step 'fixture-travel' 'Host npc99 twoshop'
$shop=Step 'fixture-shop' 'Host npc99 pair'
foreach($side in 'Host','Join'){
 $v=Get-Content "$b/npc99-$shop-$side/readback.json" -Raw|ConvertFrom-Json
 if(!$v.Native.Control -or $v.Native.Map -ne 20310){throw "Native save fixture unavailable on $side"}
}
$null=Step 'fixture-save' 'Host npc99 save_20310,Join npc99 save_20310'
$saved=Step 'fixture-saved' 'Host wait 2000,Host npc99 pair'
foreach($side in 'Host','Join'){
 $a=Get-Content "$b/npc99-$shop-$side/slot.json" -Raw|ConvertFrom-Json
 $z=Get-Content "$b/npc99-$saved-$side/slot.json" -Raw|ConvertFrom-Json
 if($a.Count -ne 16 -or $z.Count -ne 16 -or !(Compare-Object $a $z -Property File,SHA256)){throw "Missing complete native Save0 on $side"}
}
"PASS native fixture recorded $before to $saved"
