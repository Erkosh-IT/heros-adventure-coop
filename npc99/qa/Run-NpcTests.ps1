[CmdletBinding()]
param([string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[ValidateSet('Integration','Release')][string]$Tier='Integration')
$ErrorActionPreference='Stop'
$newLab=!$Run
if($newLab){$Run=& "$PSScriptRoot/Initialize-Lab.ps1" -CandidateHash $CandidateHash}
$r=(Resolve-Path $Run).Path;$b="$r/results";$send="$PSScriptRoot/Send99.ps1"
$cfg=Get-Content "$r/control/npc99.json" -Raw|ConvertFrom-Json
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
if($cfg.Candidate -cne $CandidateHash -or $wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Isolation or candidate differs'}
try{
    if(!(Test-Path "$b/npc99-index.json")){& "$PSScriptRoot/Run-Core99.ps1" -Run $r -CandidateHash $CandidateHash}
    else{& "$PSScriptRoot/Verify-NpcRun.ps1" -Run $r -CandidateHash $CandidateHash -Tier Integration}
    if($Tier -ceq 'Release'){
        if(!(Test-Path "$b/npc99-recovery-index.json")){& "$PSScriptRoot/Run-SaveMap99.ps1" -Run $r -CandidateHash $CandidateHash}
        if(!(Test-Path "$b/regression99-verdict.json")){
            $null=& $send -Run $r -Lines 'Host close,Join close' -Wait
            & "$PSScriptRoot/../regression/Run-J.ps1" -Run $r -CandidateHash $CandidateHash
        }
        if(!(Test-Path "$b/withdraw99-verdict.json")){
            & "$PSScriptRoot/../regression/Withdraw-AfterJ.ps1" -Run $r -CandidateHash $CandidateHash
        }
    }
    if($newLab -or $Tier -ceq 'Release'){$done=& $send -Run $r -Lines 'Host end' -Wait}
    & "$PSScriptRoot/Verify-NpcRun.ps1" -Run $r -CandidateHash $CandidateHash -Tier $Tier
}finally{
    if($newLab -and !(Test-Path "$b/done.txt")){
        $cmd=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
        if(!$cmd -or (Test-Path "$b/$($cmd.BaseName).status")){$null=& $send -Run $r -Lines 'Host end' -Wait}
    }
}
