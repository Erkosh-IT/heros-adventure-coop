param([Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$CutTag,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$ReloadTag,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$RepeatTag)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
$result="$r/results"
$cut="$result/deposit-cut-$CutTag"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
$stopped=Get-Content "$cut/stopped.json" -Raw|ConvertFrom-Json
$w=Get-Content "$cut/witness.json" -Raw|ConvertFrom-Json
$id=([guid]$w.Transaction).ToString('N')
$campaign=([guid]$w.Campaign).ToString('N')
$exits="$result/qa-$ReloadTag-Host/exits"
$matched=@(Get-ChildItem $exits -Filter 'process-*.json'|ForEach-Object {Get-Content $_.FullName -Raw|ConvertFrom-Json}|Where-Object PID -eq $stopped.HostPID)
if($matched.Count -ne 1 -or $matched[0].Profile -cne 'C:\Users\HeroHost' -or
    (Get-Content "$exits/exit-$($matched[0].Attempt).txt" -Raw) -notmatch '^exit=(-?\d+) utc='){throw 'No matched native Host launcher exit'}
$exitCode=[int]$Matches[1]
if($exitCode -eq 0 -or ($null -ne $stopped.HostExitCode -and $stopped.HostExitCode -ne $exitCode)){throw 'Interrupted exit code mismatch'}
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or $stopped.Candidate -cne $lab.Candidate -or
    $stopped.HostExitCode -eq 0 -or $stopped.HostPID -ne $w.PID -or $w.Pills -ne 1 -or $w.Phase -cne 'Removed' -or
    $w.Cut -cne 'BeforeNativeManualSave' -or (Get-FileHash "$cut/pending-ledger.bin").Hash -cne $stopped.PendingLedger){throw 'Invalid interruption evidence'}
$origin=[IO.File]::ReadAllText("$cut/Host.log")
if($origin -notmatch "DEPOSIT REMOVED id=$id .*pills=1 bag=$($w.AfterBag)" -or $origin -match 'DEPOSIT (SAVED|COMMITTED) id='){throw 'Wrong native interruption boundary'}
$fresh=0
$logs=@{}
foreach($tag in $ReloadTag,$RepeatTag){
    foreach($role in 'Host','Join'){
        $qa="$result/qa-$tag-$role"
        $build=Get-Content "$qa/build.json" -Raw|ConvertFrom-Json
        $slot=Get-Content "$qa/slot.json" -Raw|ConvertFrom-Json
        $before=$stopped."${role}Slot"
        if($build.CandidateSHA256 -cne $lab.Candidate -or $slot.Count -ne 16 -or
            (Compare-Object $before $slot -Property File,SHA256)){throw "Invalid or changed native slot $tag $role"}
        $log=[IO.File]::ReadAllText("$result/$tag-$role-LogOutput.log")
        $pills=if($role -ceq 'Host'){2}else{0}
        $states=[regex]::Matches($log,"COLLECTIBLE QA state [^\r\n]*pid=$($build.PID) [^\r\n]*item=23204 count=(\d+)")
        $view=[regex]::Matches($log,"STASH VIEW role=$role campaign=$campaign [^\r\n]+")
        if(!$states.Count -or $states[$states.Count-1].Groups[1].Value -ne "$pills" -or !$view.Count -or
            $view[$view.Count-1].Value -notmatch 'connected=True revision=1 rows=0 fault=\s*$'){throw "Wrong native bag or stash $role $tag"}
        if($role -ceq 'Host'){
            if($build.PID -eq $stopped.HostPID -or ($fresh -and $fresh -ne $build.PID) -or
                $log -notmatch 'DEPOSIT READY process=\S+ phase=Removed' -or $log -match 'DEPOSIT (INTENT|REMOVED|SAVED|COMMITTED) id=' -or
                (Get-FileHash "$qa/deposit-ledger.bin").Hash -cne $stopped.PendingLedger){throw 'Unexpected removal, credit or ledger change'}
            $fresh=$build.PID
            $logs[$tag]=$log
        }elseif($build.PID -ne $stopped.JoinPID){throw 'Join was replaced'}
    }
}
if(!$logs[$RepeatTag].StartsWith($logs[$ReloadTag],[StringComparison]::Ordinal) -or
    $logs[$RepeatTag].Substring($logs[$ReloadTag].Length) -notmatch 'DEPOSIT REFUSED OR HELD'){throw 'No fresh response to repeated deposit'}
$proof=@{Result='PASS';Candidate=$lab.Candidate;Case='Native removal then termination before SaveManual';Transaction=$id;
    HostPID=$stopped.HostPID;FreshHostPID=$fresh;JoinPID=$stopped.JoinPID;InMemoryBeforeTermination=1;
    FreshHostPills=2;JoinPills=0;StashPills=0;Revision=1;PendingPhase='Removed';ExitCode=$exitCode;
    PendingLedger=$stopped.PendingLedger;Cut=$CutTag;Reload=$ReloadTag;Repeat=$RepeatTag}
$proof|ConvertTo-Json|Set-Content "$cut/verified.json" -Encoding UTF8
$proof
