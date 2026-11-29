param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$PilotHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$c="$r/control";$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or (Test-Path "$r/results/events.txt") -or $cfg.Candidate -cne $CandidateHash){throw 'Fresh prepared candidate guest required'}
$file=(Resolve-Path $Pilot).Path
if((Get-FileHash $file).Hash -cne $PilotHash -or [Reflection.AssemblyName]::GetAssemblyName($file).Name -cne 'HerosAdventureCoop.BattlePilot'){throw 'Incorrect pilot binary'}
& "$PSScriptRoot/Build-Harness.ps1"|Out-Host
$obs='HerosAdventureCoop.QA.NpcActions.dll'
Copy-Item "$PSScriptRoot/bin/$obs" -Destination "$c/npc99" -Force
Copy-Item "$PSScriptRoot/gen/Guest-Npc99.ps1","$PSScriptRoot/Guest-InstallPilot.ps1","$PSScriptRoot/Guest-AdvanceDefeat.ps1" -Destination $c -Force
Copy-Item $file "$c/npc99/HerosAdventureCoop.BattlePilot.dll" -Force
$cfg.Observer=(Get-FileHash "$c/npc99/$obs").Hash
foreach($name in 'npc99.json','qa98.json',"battle100-stage-$CandidateHash.json"){$cfg|ConvertTo-Json|Set-Content "$c/$name" -Encoding ASCII}
@{Candidate=$CandidateHash;Pilot=$PilotHash;Observer=$cfg.Observer}|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
if(Test-Path "$c/await-product-pilot.flag"){[IO.File]::Delete("$c/await-product-pilot.flag")}
