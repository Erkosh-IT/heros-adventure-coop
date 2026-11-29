param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,
 [Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$PilotHash,
 [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$SeedPair,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$LastPair,
 [string]$NextCore,[ValidatePattern('^[A-F0-9]{64}$')][string]$NextCoreHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$c="$r/control";$b="$r/results";$send="$PSScriptRoot/Send100.ps1"
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or (Test-Path "$b/done.txt")){throw 'Live isolated lab required'}
[xml]$isolation=Get-Content "$r/Dual.wsb" -Raw
if($isolation.Configuration.Networking -cne 'Disable' -or $isolation.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Offline Sandbox required'}
$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json;$old=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json
if($cfg.Candidate -cne $CandidateHash -or $old.Candidate -cne $CandidateHash -or $old.Pilot -ceq $PilotHash -or
 (Get-FileHash $Pilot).Hash -cne $PilotHash -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $Pilot)).Name -cne 'HerosAdventureCoop.BattlePilot'){throw 'Unexpected pilot update'}
$coreName='HerosAdventureCoop.Diagnostics.dll'
if([bool]$NextCore -ne [bool]$NextCoreHash){throw 'Next core file and its full pin must be supplied together'}
if((Get-FileHash "$c/npc99/$coreName").Hash -cne $CandidateHash){throw 'Previously staged core differs'}
if($NextCore){
 $meta=[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $NextCore))
 if($meta.Name -cne 'HerosAdventureCoop.Diagnostics' -or $meta.Version -ne [version]'0.10.0.0' -or
    (Get-FileHash $NextCore).Hash -cne $NextCoreHash -or $NextCoreHash -ceq $CandidateHash){throw 'Unexpected next core'}
}
function FileRows($role,$tag){
 $slot=@(Get-Content "$b/npc99-$tag-$role/slot.json" -Raw|ConvertFrom-Json|ForEach-Object {$_} )
 if($slot.Count -eq 1 -and $slot[0] -is [array]){$slot=$slot[0]}
 if($slot.Count -ne 16 -or @($slot|Sort-Object File -Unique).Count -ne 16){throw 'Incomplete native slot'}
 @($slot|Sort-Object File|ForEach-Object {"$($_.File)|$($_.Bytes)|$($_.SHA256)"})
}
foreach($role in 'Host','Join'){
 $a=FileRows $role $SeedPair;$z=FileRows $role $LastPair
 if(Compare-Object $a $z){throw "Original $role disposable checkpoint changed; do not reuse"}
}
& "$PSScriptRoot/Build-Harness.ps1"|Out-Host
$null=& $send -Run $r -Lines 'Host close,Join close' -Wait
$archive=[IO.Directory]::CreateDirectory("$r/prototypes/$($old.Pilot.Substring(0,12))").FullName
Copy-Item "$c/npc99/HerosAdventureCoop.BattlePilot.dll","$c/npc99/HerosAdventureCoop.QA.NpcActions.dll","$c/battle100-pilot.json" -Destination $archive
if($NextCore){
 Copy-Item "$c/npc99/$coreName","$c/npc99.json" -Destination $archive
 Copy-Item -LiteralPath $NextCore -Destination "$c/npc99/$coreName" -Force
 $cfg.Previous=$CandidateHash;$cfg.Candidate=$NextCoreHash
}
$snap="$b/battle100-index-$($old.Pilot.Substring(0,12)).json"
Move-Item -LiteralPath "$b/battle100-index.json" -Destination $snap
if(Test-Path "$b/battle100-duel-verdict.json"){Move-Item "$b/battle100-duel-verdict.json" "$b/battle100-duel-verdict-$($old.Pilot.Substring(0,12)).json"}
if(Test-Path "$b/battle100-postbattle-verdict.json"){Move-Item "$b/battle100-postbattle-verdict.json" "$b/battle100-postbattle-verdict-$($old.Pilot.Substring(0,12)).json"}
$obs='HerosAdventureCoop.QA.NpcActions.dll'
Copy-Item $Pilot "$c/npc99/HerosAdventureCoop.BattlePilot.dll" -Force
Copy-Item "$PSScriptRoot/bin/$obs" "$c/npc99" -Force;Copy-Item "$PSScriptRoot/Guest-InstallPilot.ps1","$PSScriptRoot/gen/Guest-Npc99.ps1","$PSScriptRoot/Guest-AdvanceDefeat.ps1" $c -Force
$cfg.Observer=(Get-FileHash "$c/npc99/$obs").Hash
foreach($name in 'npc99.json','qa98.json'){$cfg|ConvertTo-Json|Set-Content "$c/$name" -Encoding ASCII}
if($NextCore){$cfg|ConvertTo-Json|Set-Content "$c/battle100-stage-$NextCoreHash.json" -Encoding ASCII}
@{Candidate=$cfg.Candidate;Pilot=$PilotHash;PreviousPilot=$old.Pilot;Observer=$cfg.Observer}|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
$null=& $send -Run $r -Lines 'Host npc99 install,Host restart,Join restart' -Wait
& "$PSScriptRoot/../../playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
