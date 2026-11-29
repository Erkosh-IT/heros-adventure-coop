param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$dir="$r/results"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.3 disposable personal loot' -or (Test-Path "$dir/done.txt")){throw 'Running offline lab required'}
$last=(Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1).BaseName
if(!(Test-Path "$dir/$last.status")){throw 'Queue busy'}
$capture='Host arm91 snapshot,Join arm91 snapshot,Host wait 1800,Host info,Join info,Host op92 export,Join op92 export'
function Stage($commands){
    $t=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $r -Lines $commands
    $limit=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$dir/$t.status")){if([datetime]::UtcNow -gt $limit -or (Test-Path "$dir/done.txt")){throw "Missing $t completion"};Start-Sleep 2}
    if((Get-Content "$dir/$t.status" -Raw).Trim() -cne 'OK'){throw "Stage $t failed"}
    $t
}
function Native($tag,$role,$pills,$flag){
    $b=Get-Content "$dir/qa-$tag-$role/build.json" -Raw|ConvertFrom-Json
    $log="$dir/$tag-$role-LogOutput.log"
    $entry=(Select-String -LiteralPath $log -Pattern "COLLECTIBLE QA state .* pid=$($b.PID) .* map=1301 "|Select-Object -Last 1).Line
    if($b.CandidateSHA256 -cne $lab.Candidate -or $b.Profile -cne "C:\Users\Hero$role" -or
        $entry -cnotmatch "item=23204 count=$pills story=False control=True building=11 name=xianglu1_2_2 exact=True picked=$flag pills=$pills "){throw "Unexpected native state $tag $role"}
    $b
}
'1301'|Set-Content "$r/control/nav-map.txt"
$start=Stage "Host close,Join close,Host seed91 shrine same,Host restart,Join restart,Host op92 menus,Join op92 menus,$capture"
foreach($side in 'Host','Join'){$null=Native $start $side 0 'False'}
$one=Stage "Host op92 click,Host wait 2500,$capture"
$null=Native $one 'Host' 2 'True';$null=Native $one 'Join' 0 'False'
$save=Stage "Host op92 save,Join op92 save,$capture"
$loaded=Stage "Host close,Join close,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 4500,$capture"
$consumed=foreach($side in 'Host','Join'){
    Get-Content "$dir/qa-$save-$side/personal-requests.json" -Raw|ConvertFrom-Json
}
$consumed|ConvertTo-Json -Depth 4|Set-Content "$dir/asymmetric-consumed-$save.json"
& "$PSScriptRoot/Verify-PersonalAsymmetricReload.ps1" -Run $r -Before $start -First $one -Saved $save -Reload $loaded
