param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$dir="$r/results";$v="$r/verifiers"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.4 disposable team stash'){throw 'Wrong lab'}
$manifest="$dir/stash-cases.json"
if(Test-Path $manifest){throw 'Existing capture sequence'}
$cases=[ordered]@{}
$checks='Host arm91 snapshot,Join arm91 snapshot,Host wait 2200,Host info,Join info,Host op92 export,Join op92 export'
function Stage($case,$lines,$operation){
    if($operation){
        $last=Get-ChildItem "$r/commands" -File -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
        $next=if($last){1+[int]$last.BaseName}else{1}
        Set-Content ("$r/control/stash-operation-{0:d3}.txt" -f $next) $operation
    }
    $limit=[DateTime]::UtcNow.AddMinutes(15)
    $tag=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $r -Lines $lines
    $cases[$case]=$tag
    $cases|ConvertTo-Json -Depth 5|Set-Content $manifest
    while(!(Test-Path "$dir/$tag.status")){
        if((Test-Path "$dir/done.txt") -or [DateTime]::UtcNow -gt $limit){throw "Timeout $tag $case"}
        Start-Sleep 2
    }
    if((Get-Content "$dir/$tag.status" -Raw).Trim() -cne 'OK'){throw "Guest failed $tag $case"}
    return $tag
}
function ObjectCase($object,$before,$first){
    $seq=& "$v/Drive-PersonalObject.ps1" -Run $r -Object $object -Before $before -First $first
    $cases[$object]=$seq;$cases|ConvertTo-Json -Depth 5|Set-Content $manifest
    $verifyName=if($object -ceq 'stove'){'Stove'}else{'Bush'}
    $proof=& "$v/Verify-PersonalLoot.ps1" -Run $r -Object $verifyName -FirstRole $first -Before $seq.Before -First $seq.First -Both $seq.Both -Repeated $seq.Repeat -Saved $seq.Save -Reload $seq.Reload
    $proof|ConvertTo-Json -Depth 5|Set-Content "$dir/stash-personal-$object.json"
    $seq
}
$initial=Stage 'Initial' "Host op92 menus,Join op92 menus,Host wait 3500,$checks"
$null=Stage 'JoinAway' 'Join close,Host wait 10000,Host info,Host op92 export'
$rejoined=Stage 'JoinBack' "Join restart,Join op92 menus,Host wait 3500,$checks"
$restarted=Stage 'HostBack' "Host close,Host op92 waitready,Host restart,Host op92 menus,Host wait 3500,$checks" 'seal'
$replayed=Stage 'Stale' "Host op92 waitready,Host wait 5000,$checks" 'replay'
$stove=ObjectCase 'stove' $replayed 'Host'
'1400'|Set-Content "$r/control/nav-map.txt"
$forest=Stage 'Forest' "Host close,Join close,Host seed91 forest same,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 2500,$checks"
$bush=ObjectCase 'bush' $forest 'Join'
$movement=& "$v/Drive-PersonalMaps.ps1" -Run $r -Before $bush.Reload
$movement|ConvertTo-Json -Depth 6|Set-Content "$dir/stash-movement-maps.json"
$h=Stage 'Corrupt' "Host close,Host op92 waitready,Host restart,Host op92 menus,Host wait 8000,$checks" 'corrupt'

