param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidateSet('stove','bush')][string]$Object,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,[ValidateSet('Host','Join')][string]$First='Host')
$ErrorActionPreference='Stop'
$dir=Join-Path (Resolve-Path $Run) results
$lab=Get-Content "$Run/control/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.3 disposable personal loot'){throw 'Personal loot guest required'}
$second=if($First -eq 'Host'){'Join'}else{'Host'}
$id,$quantity,$map,$building=if($Object -eq 'stove'){23204,2,1301,11}else{27103,1,1400,6}
$checks='Host arm91 snapshot,Join arm91 snapshot,Host wait 2500,Host info,Join info,Host op92 export,Join op92 export'
function WaitStage($tag){
    $limit=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$dir/$tag.status")){
        if((Test-Path "$dir/done.txt") -or [datetime]::UtcNow -gt $limit){throw "No completion for $tag"}
        Start-Sleep 2
    }
    if((Get-Content "$dir/$tag.status" -Raw).Trim() -cne 'OK'){throw "Guest failed $tag"}
}
function Stage($name,$lines){
    $tag=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $Run -Lines $lines
    "$tag $name"|Add-Content "$dir/personal-$Object-$Before.txt"
    WaitStage $tag
    return $tag
}
function ReadObject($tag,$role,[bool]$picked){
    $b=Get-Content "$dir/qa-$tag-$role/build.json" -Raw|ConvertFrom-Json
    if($b.CandidateSHA256 -cne $lab.Candidate){throw 'Snapshot build mismatch'}
    $log="$dir/$tag-$role-LogOutput.log"
    $state=(Select-String -LiteralPath $log -Pattern "COLLECTIBLE QA state .* pid=$($b.PID) .*map=$map " |Select-Object -Last 1).Line
    $count=if($picked){$quantity}else{0}
    if(!$state -or $state -cnotmatch "item=$id count=$count story=False control=True building=$building name=\S+ exact=True picked=$picked "){
        throw "$tag $role native state differs: $state"
    }
    $state
}
WaitStage $Before
foreach($role in $First,$second){$null=ReadObject $Before $role $false}
$one=Stage "$First-only" "$First op92 click,$First wait 4000,$checks"
$null=ReadObject $one $First $true
$null=ReadObject $one $second $false
$two=Stage 'both picked' "$second op92 click,$second wait 4000,$checks"
foreach($role in $First,$second){$null=ReadObject $two $role $true}
$repeat=Stage 'repeated search by both' "$First op92 click,$second op92 click,$checks"
foreach($role in $First,$second){$null=ReadObject $repeat $role $true}
$save=Stage 'both Save0' "Host op92 save,Join op92 save,$checks"
$reload=Stage 'both restart and reload' "Host close,Join close,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 4000,$checks"
foreach($role in $First,$second){$null=ReadObject $reload $role $true}
[pscustomobject]@{Before=$Before;First=$one;Both=$two;Repeat=$repeat;Save=$save;Reload=$reload}
