param([Parameter(Mandatory)][ValidateSet('Integration','Release')][string]$Tier,[Parameter(Mandatory)][string]$Release,[string]$Run,[switch]$KeepFailedSandbox,[switch]$Resume)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$rel=(Resolve-Path $Release).Path
$pin=(Get-Content "$rel/build.json" -Raw|ConvertFrom-Json).SHA256
$dll='HerosAdventureCoop.Diagnostics.dll'
if([Reflection.AssemblyName]::GetAssemblyName("$rel/$dll").Version -ne [version]'0.9.7.0' -or (Get-FileHash "$rel/$dll").Hash -cne $pin){throw 'Candidate archive identity mismatch'}
$owned=$null
$ownsCommands=$false
$passed=$false
if(!$Run){
    $seed='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
    $Run=& "$mod/deposit/qa/Prepare-DepositLab.ps1" -Candidate "$mod/build/deposit-0.9.5-1819dbdf/$dll" -ExpectedSHA256 $seed
    & "$PSScriptRoot/Prepare-FundingNavigator.ps1" -Run $Run
    & "$PSScriptRoot/Use-FundingSeed.ps1" -Run $Run
}
$r=(Resolve-Path $Run).Path
$d="$r/results"
$c="$r/control"
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
if((Split-Path $r) -cne "$mod\build" -or $wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable' -or
    (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256 -or (Test-Path "$d/done.txt")){throw 'Unexpected or completed lab'}
$lock=[IO.File]::Open("$r/qa97.lock",'OpenOrCreate','ReadWrite','None')
$history=@()
$script:historyIndex=0
if($Resume){
    if(!(Test-Path "$r/qa97-staged.txt") -or !(Test-Path "$d/replay97-stages.txt") -or (Get-Content "$c/withdrawal-case-candidate.txt" -Raw).Trim() -cne $pin){
        $lock.Dispose();throw 'No matching staged candidate to resume'
    }
    $history=@(Get-Content "$d/replay97-stages.txt")
}
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
function EnsureBoot{
    $lastBoot=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
    if($lastBoot.RecordId -ne $boot.BootRecord -or $lastBoot.TimeCreated.ToUniversalTime().ToString('o') -cne $boot.BootUTC){throw 'Physical host restarted'}
}
function Stage($commands,$case,$action){
    EnsureBoot
    if($script:historyIndex -lt $history.Count){
        $line=$history[$script:historyIndex]
        $script:historyIndex++
        if($line -cnotmatch '^([0-9]{3}) '){throw 'Invalid prior stage'}
        $tag=$Matches[1]
        if($line -cne "$tag $case $action $commands" -or !(Test-Path "$d/$tag.status") -or
            (Get-Content "$d/$tag.status" -Raw).Trim() -cne 'OK' -or
            ((Get-Content "$r/commands/$tag.txt") -join ',') -cne $commands){throw "Cannot resume incomplete or different stage $tag"}
        return $tag
    }
    $last=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
    $tag='{0:D3}' -f (1+[int]$last.BaseName)
    if($action){
        $op=if($action -cin 'upgrade96','withdraw'){$action}else{'case96'}
        if($op -ceq 'case96'){@{Case=$case;Action=$action}|ConvertTo-Json|Set-Content "$c/case96-$tag.json"}
        $op|Set-Content "$c/stash-operation-$tag.txt"
    }
    $sent=& "$mod/recovery/qa/Send92.ps1" -Run $r -Lines $commands
    if($sent -cne $tag){throw 'Stage queue raced'}
    "$tag $case $action $commands"|Add-Content "$d/replay97-stages.txt"
    $expires=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$d/$tag.status")){
        if((Test-Path "$d/done.txt") -or [datetime]::UtcNow -gt $expires){throw "Stage $tag stopped or timed out"}
        Start-Sleep 2
    }
    if((Get-Content "$d/$tag.status" -Raw).Trim() -cne 'OK'){throw "Stage $tag failed, see $d"}
    return $tag
}
$snap='Host arm91 snapshot,Join arm91 snapshot,Host wait 2500,Host info,Join info,Host op92 export,Join op92 export'
try{
    if(!(Test-Path "$d/events.txt")){
        $other=@(Get-Process -Name WindowsSandboxClient,WindowsSandboxRemoteSession,WindowsSandbox,vmmemWindowsSandbox -ErrorAction SilentlyContinue)
        if($other.Count){throw 'A different Sandbox may be active; use its qualified funded run or wait for its owner'}
        $owned=Start-Process "$env:WINDIR/System32/WindowsSandbox.exe" -ArgumentList ('"'+$r+'\Dual.wsb"') -WindowStyle Hidden -PassThru
        $ownsCommands=$true
        & "$PSScriptRoot/Drive-Funding.ps1" -Run $r
    }
    if(!(Test-Path "$d/deposit-native-readback.json")){throw 'Supplied live lab has no verified native funded checkpoint yet'}
    if(!$Resume -and $Tier -ceq 'Release' -and (Test-Path "$d/replay97-stages.txt")){throw 'Release requires an untouched fresh disposable run'}
    $ownsCommands=$true
    if($Resume -and $history[0] -match '^\d{3} C upgrade96 '){
        $before=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 5000,$snap" 'C' 'upgrade96'
    }elseif(!(Test-Path "$r/qa97-staged.txt")){
        & "$PSScriptRoot/Stage-Replay.ps1" -Run $r -Release $rel
        $before=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 5000,$snap" 'C' 'upgrade96'
    }else{
        if((Get-Content "$c/withdrawal-case-candidate.txt" -Raw).Trim() -cne $pin){throw 'Different candidate in live lab'}
        $before=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 5000,$snap" 'C' 'restore'
    }
    $cut=Stage 'Host op92 waitready' 'C' 'cut'
    # Observe the actual fresh Join inventory while its authority is offline, before replay is possible.
    $preimage=Stage 'Host close,Join restart,Join op92 menus,Join arm91 snapshot,Join wait 2500,Join info,Join op92 export' 'C'
    $saved=Stage "Host restart,Host op92 menus,Host wait 10000,Host wait 5000,$snap" 'C'
    $fresh=Stage "Join close,Join restart,Join op92 menus,Host wait 6500,$snap" 'C'
    $retry=Stage "Host op92 waitready,Host wait 3500,$snap" 'C' 'withdraw'
    $proof=& "$PSScriptRoot/Verify-Replay.ps1" -Run $r -Before $before -Cut $cut -Preimage $preimage -Saved $saved -Reload $fresh -Retry $retry
    $proof|ConvertTo-Json|Set-Content "$d/replay97-C-$cut.json"
    if($Tier -ceq 'Release'){
        $before=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 5000,$snap" 'Mid' 'restore'
        $cut=Stage 'Host op92 waitready' 'Mid' 'cut'
        $after=Stage "Join restart,Join op92 menus,Host wait 6500,$snap" 'Mid'
        $retry=Stage "Host op92 waitready,Host wait 3500,$snap" 'Mid' 'withdraw'
        if(!(Test-Path "$d/qa-$after-Join/slot.json") -and (Test-Path "$d/qa-$retry-Join/slot-residue.json") -and
            (Test-Path "$d/operation-$after-Join-export-error.txt") -and
            (Select-String -LiteralPath "$d/operation-$after-Join-export-error.txt" -SimpleMatch 'Unexpected QA slot contents' -Quiet)){
            # Recover an interrupted evidence collection using a second real negative input. The first complete
            # post-reload inventory/slot measurement remains the baseline for this repeated-input comparison.
            $after=$retry
            $retry=Stage "Host op92 waitready,Host wait 3500,$snap" 'Mid' 'withdraw'
        }
        $mid=& "$mod/withdrawal/qa/cases/Verify-Case.ps1" -Run $r -Case Mid -Before $before -Cut $cut -Final $after -Retry $retry
        $mid|ConvertTo-Json|Set-Content "$d/replay97-Mid-$cut.json"
    }
    $passed=$true
}catch{
    if($ownsCommands){
        @{Candidate=$pin;Error=$_.Exception.Message;UTC=[datetime]::UtcNow.ToString('o');Tier=$Tier}|
            ConvertTo-Json|Set-Content "$d/replay97-error-$([datetime]::UtcNow.Ticks).json"
    }
    throw
}finally{
    # End only the two processes owned by this run's guarded guest controller.
    try{
        $last=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
        if($ownsCommands -and ($passed -or !$KeepFailedSandbox) -and (Test-Path "$d/events.txt") -and !(Test-Path "$d/done.txt") -and (!$last -or (Test-Path "$d/$($last.BaseName).status"))){
            $tag=& "$mod/recovery/qa/Send92.ps1" -Run $r -Lines 'Host end'
            $until=[datetime]::UtcNow.AddSeconds(90)
            while(!(Test-Path "$d/done.txt") -and [datetime]::UtcNow -lt $until){Start-Sleep 1}
            if(!(Test-Path "$d/done.txt") -or (Get-Content "$d/done.txt" -Raw).Trim() -cne 'finished'){throw "Unconfirmed cleanup, see $d"}
            foreach($side in 'Host','Join'){
                $records=@(Get-ChildItem $d -Filter "$tag-$side-exit-*.txt")
                if($records.Count -ne 1 -or (Get-Content $records[0].FullName -Raw) -cnotmatch '^exit=0 '){throw "Missing $side normal exit"}
            }
        }
    }finally{$lock.Dispose()}
}
& "$PSScriptRoot/Verify-GameRun.ps1" -Run $r -Tier $Tier
