param([Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before)
$ErrorActionPreference='Stop'
$dir=Join-Path (Resolve-Path $Run) results
$manifest=Get-Content "$Run/control/recovery-lab.json" -Raw|ConvertFrom-Json
if($manifest.Scope -cne 'TheLastGame GSE 0.9.3 disposable personal loot'){throw 'Personal-loot guest required'}
$checks='Host arm91 snapshot,Join arm91 snapshot,Host wait 2500,Host info,Join info,Host op92 export,Join op92 export'
function Stage($case,$lines){
    $tag=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $Run -Lines $lines
    "$tag $case"|Add-Content "$dir/personal-maps-$Before.txt"
    $limit=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$dir/$tag.status")){
        if([datetime]::UtcNow -gt $limit -or (Test-Path "$dir/done.txt")){throw "Missing stage $tag"}
        Start-Sleep 2
    }
    if((Get-Content "$dir/$tag.status" -Raw).Trim() -cne 'OK'){throw "Failed stage $tag"}
    $tag
}
$stops=@{}
foreach($role in 'Host','Join'){
    $b=Get-Content "$dir/qa-$Before-$role/build.json" -Raw|ConvertFrom-Json
    $state=(Select-String -LiteralPath "$dir/$Before-$role-LogOutput.log" -Pattern "COLLECTIBLE QA state .* pid=$($b.PID) .*map=1400 " |Select-Object -Last 1).Line
    if($b.CandidateSHA256 -cne $manifest.Candidate -or $state -notmatch 'grid=\((\d+), (\d+), 0\) .*story=False control=True'){throw "Invalid forest starting state $role"}
    $stops[$role]="$($Matches[1]),$($Matches[2])"
}
$hostWalk=Stage 'Host walks' "Host arm91 walk_33_8,Host wait 5500,$checks"
$joinWalk=Stage 'Join walks' "Join arm91 walk_33_7,Join wait 5500,$checks"
$apart=Stage 'Host travels to village' "Host op92 preforest,Host wait 6500,$checks"
$again=Stage 'Host restarts from forest manual slot' "Host close,Host restart,Host op92 menus,Host wait 5000,$checks"
$walkArgs=@{Run=$Run;SHA256=$manifest.Candidate}
& "$PSScriptRoot/Verify-PersonalAnimation.ps1" @walkArgs -Moving Host -Before $Before -After $hostWalk -OriginCell $stops.Host -StopCell '33,8' -ReceiverCell $stops.Join
& "$PSScriptRoot/Verify-PersonalAnimation.ps1" @walkArgs -Moving Join -Before $hostWalk -After $joinWalk -OriginCell $stops.Join -StopCell '33,7' -ReceiverCell '33,8'
& "$PSScriptRoot/Verify-PersonalMaps.ps1" -Run $Run -Together $joinWalk -Apart $apart -Rejoined $again
