param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$qa="$m/battle100/qa";$b="$r/results"
$core='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$b/battle100-index.json") -or (Test-Path "$b/done.txt")){throw 'Fresh running lab required'}
foreach($role in 'Host','Join'){
 $installed=Get-Content "$b/battle100-$role-installed.json" -Raw|ConvertFrom-Json
 $v=Get-Content "$b/stash98-001-$role/readback.json" -Raw|ConvertFrom-Json
 if($installed.Candidate -cne $core -or $v.Map -ne 1301 -or $v.Role -cne $role){throw "Missing normal initial load on $role"}
}
# Cold profiles display patch notes on first launch. Restart both owned games normally while still at the unchanged seed.
& "$qa/Send100.ps1" -Run $r -Lines 'Host close,Join close,Host restart,Join restart' -Wait
& "$m/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
& "$qa/Run-Duel.ps1" -Run $r -CandidateHash $core -Trial
& "$qa/Complete-Duel.ps1" -Run $r -CandidateHash $core
& "$PSScriptRoot/Verify-Panel.ps1" -Run $r
