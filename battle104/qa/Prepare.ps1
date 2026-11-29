param()
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$donor="$mod/battle100/qa"
$prepare=[IO.File]::ReadAllText("$donor/Initialize-BattleLab.ps1")
# Reuse the archived native adapter and current observer build cache without regenerating any 0.10.0 files.
$prepare=$prepare.Replace('& "$PSScriptRoot/Build-Harness.ps1"|Out-Host','if(!(Test-Path "$PSScriptRoot/bin/HerosAdventureCoop.QA.NpcActions.dll")){throw "Missing cached verifier"}')
$prepare=$prepare.Replace('$PSScriptRoot',$donor)
$hash='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
$gen=[IO.Directory]::CreateDirectory("$PSScriptRoot/gen").FullName
[IO.File]::WriteAllText("$gen/PrepareBase.ps1",$prepare)
$run=& "$gen/PrepareBase.ps1" -Candidate "$mod/build/battle-0.10.0-247fe3ff/HerosAdventureCoop.Diagnostics.dll" -CandidateHash $hash -PrepareOnly
$dir=(Resolve-Path $run).Path
[IO.File]::WriteAllText("$dir/control/await-product-pilot.flag","0.10.4 native rank-two build")
$dir

