param([Parameter(Mandatory)][string]$Run,[ValidatePattern('^\d{3}$')][string]$ResumeBefore,
    [ValidatePattern('^\d{3}$')][string]$SavedTag,[ValidatePattern('^\d{3}$')][string]$PendingTag,
    [ValidatePattern('^\d{3}$')][string]$FinalTag)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d="$r/results"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or (Get-FileHash "$r/control/upgrade/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Wrong candidate'}
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
$snap='Host arm91 snapshot,Join arm91 snapshot,Host wait 2500,Host info,Join info,Host op92 export,Join op92 export'
function Stage($commands,$op){
    $now=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
    if($now.RecordId -ne $boot.BootRecord -or $now.TimeCreated.ToUniversalTime().ToString('o') -cne $boot.BootUTC){throw 'Physical host rebooted'}
    $last=Get-ChildItem "$r/commands" -Filter '???.txt' | Sort-Object Name | Select-Object -Last 1
    if($op){$op|Set-Content ("$r/control/stash-operation-{0:D3}.txt" -f (1+[int]$last.BaseName))}
    $tag=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $r -Lines $commands
    $until=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$d/$tag.status")){
        if((Test-Path "$d/done.txt") -or [datetime]::UtcNow -ge $until){throw "Unfinished stage $tag"}
        Start-Sleep 2
    }
    if((Get-Content "$d/$tag.status" -Raw).Trim() -cne 'OK'){throw "Failed stage $tag"}
    $tag
}
function AssertPair($tag,$joinCount,$revision){
    foreach($role in 'Host','Join'){
        $meta=Get-Content "$d/qa-$tag-$role/build.json" -Raw | ConvertFrom-Json
        if($meta.CandidateSHA256 -cne $lab.Candidate){throw "Wrong $role build $tag"}
        $count=if($role -ceq 'Host'){1}else{$joinCount}
        $log=Get-Content "$d/$tag-$role-LogOutput.log"
        $state=($log|Select-String "COLLECTIBLE QA state .* pid=$($meta.PID) .*map=1301 " | Select-Object -Last 1).Line
        $view=($log|Select-String "STASH VIEW role=$role " | Select-Object -Last 1).Line
        $rows=if($revision -eq 2){1}else{0}
        if($state -cnotmatch "item=23204 count=$count .*pills=$count " -or $view -cnotmatch "connected=True revision=$revision rows=$rows fault=\s*$"){throw "Native inventory or stash mismatch at $tag $role"}
    }
}
$s=[ordered]@{}
if($ResumeBefore){$s.Before=$ResumeBefore}else{
    $s.Before=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 5000,$snap" 'upgrade96'
}
AssertPair $s.Before 0 2
if(($SavedTag -or $PendingTag -or $FinalTag) -and
    !($ResumeBefore -and $SavedTag -and $PendingTag -and $FinalTag -and
      [int]$ResumeBefore -lt [int]$SavedTag -and [int]$SavedTag -lt [int]$PendingTag -and [int]$PendingTag -lt [int]$FinalTag)){
    throw 'Resume needs four ordered, independently verified stage exports'
}
$s.Saved=if($SavedTag){$SavedTag}else{Stage "Host op92 waitready,Host wait 10000,Host wait 5000,$snap" 'withdraw'}
AssertPair $s.Saved 1 3
$s.PendingRestart=if($PendingTag){$PendingTag}else{Stage "Host close,Host restart,Host op92 menus,Host wait 6000,$snap"}
AssertPair $s.PendingRestart 1 3
$s.Final=if($FinalTag){$FinalTag}else{Stage "Join close,Join restart,Join op92 menus,Host wait 6000,$snap"}
AssertPair $s.Final 1 4
$s.Repeated=Stage "Host op92 waitready,Host wait 3000,$snap" 'withdraw'
AssertPair $s.Repeated 1 4
$s.Reload=Stage "Host close,Join close,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 6000,$snap"
AssertPair $s.Reload 1 4
$s|ConvertTo-Json|Set-Content "$d/withdrawal-stages.json"
