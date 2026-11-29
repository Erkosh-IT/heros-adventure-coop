param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
$c="$r/control"
if((Split-Path $r) -cne "$mod\build" -or (Test-Path "$r/results/done.txt")){throw 'Expected active project lab'}
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Offline guest required'}
if((Get-FileHash $Candidate).Hash -cne $CandidateHash -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $Candidate)).Version -ne [version]'0.10.0.0'){throw 'Unexpected candidate identity'}
$prior=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if($prior.Candidate -ceq $CandidateHash){throw 'Candidate already staged'}
if($prior.Candidate -cne 'B671DF0D281A4ED7FB34C11FE347AFCD21D40797776183F3D7C924B27DC0EEE4' -and !(Test-Path "$c/battle100-stage-$($prior.Candidate).json")){throw 'Unknown prior candidate'}
& "$PSScriptRoot/Build-Harness.ps1"|Out-Host
$send="$PSScriptRoot/Send100.ps1"
$null=& $send -Run $r -Lines 'Host close,Join close' -Wait
$dir="$c/npc99"
$dll='HerosAdventureCoop.Diagnostics.dll'
$bot='HerosAdventureCoop.QA.StashActions.dll'
$observer='HerosAdventureCoop.QA.NpcActions.dll'
Copy-Item -LiteralPath $Candidate -Destination "$dir/$dll" -Force
Copy-Item -LiteralPath "$PSScriptRoot/bin/$bot","$PSScriptRoot/bin/$observer" -Destination $dir -Force
Copy-Item -LiteralPath "$PSScriptRoot/gen/Guest-Npc99.ps1" -Destination $c -Force
Copy-Item -LiteralPath "$PSScriptRoot/Guest-InspectTransport.ps1","$PSScriptRoot/Guest-AdvanceDefeat.ps1" -Destination $c -Force
$next=@{Candidate=$CandidateHash;Previous=$prior.Candidate;Adapter=(Get-FileHash "$dir/$bot").Hash;Observer=(Get-FileHash "$dir/$observer").Hash}
$next|ConvertTo-Json|Set-Content "$c/npc99.json" -Encoding ASCII
$next|ConvertTo-Json|Set-Content "$c/battle100-stage-$CandidateHash.json" -Encoding ASCII
$null=& $send -Run $r -Lines 'Host npc99 install' -Wait
@{Candidate=$CandidateHash;Adapter=$next.Adapter}|ConvertTo-Json|Set-Content "$c/qa98.json" -Encoding ASCII
$null=& $send -Run $r -Lines 'Host restart,Join restart' -Wait
& "$mod/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
