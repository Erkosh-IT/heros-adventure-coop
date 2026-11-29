param([Parameter(Mandatory)][string]$Run,[ValidatePattern('^\d{3}$')][string]$ResumeCut,[ValidatePattern('^\d{3}$')][string]$ResumeReload)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d="$r/results"
if(!(Test-Path "$r/verifiers/Recovery-Guest-before-cut.ps1") -or (Test-Path "$d/done.txt") -or (!$ResumeCut -and (Get-ChildItem $d -Filter 'deposit-case-*.json'))){throw 'Freshly staged cut extension required'}
if([bool]$ResumeCut -ne [bool]$ResumeReload){throw 'Both recovery evidence tags required'}
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
function CheckBoot{
    $row=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
    if($row.RecordId -ne $boot.BootRecord -or $row.TimeCreated.ToUniversalTime().ToString('o') -cne $boot.BootUTC){throw 'Physical host restarted; stop game execution'}
}
function Stage($lines,$operation){
    CheckBoot
    $last=(Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1).BaseName
    if(!(Test-Path "$d/$last.status")){throw 'Queue busy'}
    if($operation){
        $control=("$r/control/stash-operation-{0:D3}.txt" -f (1+[int]$last))
        if(Test-Path $control){throw 'Operation already scheduled'}
        $operation|Set-Content $control
    }
    $tag=& "$PSScriptRoot/../../../recovery/qa/Send92.ps1" -Run $r -Lines $lines
    $end=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$d/$tag.status")){
        CheckBoot
        if($lines -ceq 'Host end' -and (Test-Path "$d/done.txt")){
            if((Get-Content "$d/done.txt" -Raw).Trim() -cne 'finished'){throw 'Unexpected shutdown marker'}
            foreach($role in 'Host','Join'){
                $record=@(Get-ChildItem $d -Filter "$tag-$role-exit-*.txt")
                if($record.Count -ne 1 -or (Get-Content $record[0].FullName -Raw) -notmatch '^exit=0 '){throw "Unconfirmed final $role shutdown"}
            }
            return $tag
        }
        if((Test-Path "$d/done.txt") -or [datetime]::UtcNow -gt $end){throw "No completion for $tag"}
        Start-Sleep 3
    }
    if((Get-Content "$d/$tag.status" -Raw).Trim() -cne 'OK'){throw "Guest failed $tag"}
    $tag
}
$snap='Host arm91 snapshot,Join arm91 snapshot,Host wait 2500,Host info,Join info,Host op92 export,Join op92 export'
'1301'|Set-Content "$r/control/nav-map.txt"
if($ResumeCut){
    $last=(Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1).BaseName
    if(!(Test-Path "$d/deposit-cut-$ResumeCut/stopped.json") -or (Get-Content "$d/$ResumeReload.status" -Raw).Trim() -cne 'OK' -or
        [int]$last -ne 1+[int]$ResumeReload -or (Get-Content "$d/$last.status" -Raw) -notmatch 'Recovery operation failed Host' -or
        (Test-Path "$d/deposit-cut-$ResumeCut/verified.json")){throw 'Interrupted retry cannot resume from this evidence'}
    $cut=$ResumeCut;$freshAfter=$ResumeReload
}else{
$kept=@(Get-ChildItem $d -Filter 'deposit-preimage-retain-*.json' -File)
if($kept.Count -gt 1){throw 'Ambiguous retained checkpoint'}
if($kept.Count -eq 1){
    $proof=Get-Content "$d/deposit-native-readback.json" -Raw|ConvertFrom-Json
    $fresh=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 3500,$snap" 'cut-new'
    foreach($role in 'Host','Join'){
        $pre=Get-Content "$d/qa-$($proof.Preimage)-$role/slot.json" -Raw|ConvertFrom-Json
        $now=Get-Content "$d/qa-$fresh-$role/slot.json" -Raw|ConvertFrom-Json
        if($pre.Count -ne 16 -or $now.Count -ne 16 -or (Compare-Object $pre $now -Property File,SHA256)){throw "Retained $role preimage mismatch"}
    }
}else{
$initial=Stage "Host close,Join close,Host seed91 shrine same,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 3500,$snap" 'cut-new'
$one=Stage "Host op92 click,Host wait 3500,$snap"
$saved=Stage "Host op92 save,Join op92 save,$snap"
$fresh=Stage "Host close,Join close,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 4000,$snap"
$consumed=foreach($side in 'Host','Join'){Get-Content "$d/qa-$saved-$side/personal-requests.json" -Raw|ConvertFrom-Json}
$consumed|ConvertTo-Json -Depth 4|Set-Content "$d/asymmetric-consumed-$saved.json"
& "$r/verifiers/Verify-PersonalAsymmetricReload.ps1" -Run $r -Before $initial -First $one -Saved $saved -Reload $fresh
}
$cut=Stage 'Host op92 waitready' 'cut'
$freshAfter=Stage "Host op92 waitready,Host restart,Host op92 menus,Host wait 4500,$snap" 'remove'
}
$retry=Stage "Host op92 waitready,Host wait 2500,$snap" 'deposit'
& "$PSScriptRoot/Verify-InterruptedDeposit.ps1" -Run $r -CutTag $cut -ReloadTag $freshAfter -RepeatTag $retry
'1400'|Set-Content "$r/control/nav-map.txt"
$forest=Stage "Host close,Join close,Host seed91 forest same,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 3500,$snap" 'forest-new'
CheckBoot
$seq=& "$r/verifiers/Drive-PersonalObject.ps1" -Run $r -Object bush -Before $forest -First Join
$proof=& "$r/verifiers/Verify-PersonalLoot.ps1" -Run $r -Object Bush -FirstRole Join -Before $seq.Before -First $seq.First -Both $seq.Both -Repeated $seq.Repeat -Saved $seq.Save -Reload $seq.Reload
$proof|ConvertTo-Json -Depth 6|Set-Content "$d/deposit-forest-verified.json"
CheckBoot
$moves=& "$r/verifiers/Drive-PersonalMaps.ps1" -Run $r -Before $seq.Reload
$moves|ConvertTo-Json -Depth 6|Set-Content "$d/deposit-movement-maps.json"
$null=Stage 'Host end'
