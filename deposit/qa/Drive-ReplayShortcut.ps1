param([Parameter(Mandatory)][string]$Run,[ValidatePattern('^[0-9]{3}$')][string]$VerifyReplayTag)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$d="$r/results"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
$result=Get-Content "$d/deposit-native-readback.json" -Raw|ConvertFrom-Json
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
if($result.Candidate -cne $lab.Candidate -or $result.StashPills -ne 1 -or (!$VerifyReplayTag -and (Test-Path "$d/done.txt"))){throw 'Completed deposit and live lab required'}
$snap='Host arm91 snapshot,Join arm91 snapshot,Host wait 1800,Host info,Join info,Host op92 export,Join op92 export'
function Stage($operation){
    $id=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
    if($id.RecordId -ne $boot.BootRecord){throw 'Physical host restarted'}
    $last=Get-ChildItem "$r/commands" -Filter '???.txt' |Sort-Object Name|Select-Object -Last 1
    if(!(Test-Path "$d/$($last.BaseName).status")){throw 'Pending stage'}
    $op="$r/control/stash-operation-{0:D3}.txt" -f (1+[int]$last.BaseName)
    if(Test-Path $op){throw 'Existing operation'}
    $operation|Set-Content $op
    $tag=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $r -Lines "Host op92 waitready,Host wait 4500,$snap"
    $end=[datetime]::UtcNow.AddMinutes(4)
    while(!(Test-Path "$d/$tag.status")){if([datetime]::UtcNow -gt $end -or (Test-Path "$d/done.txt")){throw 'Capture did not finish'};Start-Sleep 2}
    if((Get-Content "$d/$tag.status" -Raw).Trim() -cne 'OK'){throw "Stage $tag failed"}
    $tag
}
$pre=$result.HostRestart
$stale=if($VerifyReplayTag){$VerifyReplayTag}else{Stage 'replay'}
$replay=Get-Content "$d/stash-relay-replay-$stale.json" -Raw|ConvertFrom-Json
if($replay.CurrentSession -ceq $replay.OldSession -or $replay.PreviousHostPID -eq $replay.HostPID -or $replay.PreviousJoinPID -ne $replay.JoinPID -or
    $replay.ReadLength -ne 96 -or $replay.StateLength -ne 113 -or $replay.ReadSHA256 -cnotmatch '^[0-9A-F]{64}$' -or $replay.StateSHA256 -cnotmatch '^[0-9A-F]{64}$'){throw 'Unexpected stale exchange'}
function Unchanged($tag,$role){
    $log=[IO.File]::ReadAllText("$d/$tag-$role-LogOutput.log")
    $current=@($log -split '\r?\n'|Where-Object {$_ -cmatch "STASH VIEW role=$role "})[-1]
    $expected=if($role -ceq 'Host'){1}else{0}
    if($current -cnotmatch "session=$($replay.CurrentSession) connected=True revision=2 rows=1 fault=\s*$" -or
       (@($log -split '\r?\n'|Where-Object {$_ -match 'COLLECTIBLE QA state '})[-1] -notmatch "item=23204 count=$expected .*pills=$expected ")){throw "Changed stash or bag on $role $tag"}
    $before=Get-Content "$d/qa-$pre-$role/slot.json" -Raw|ConvertFrom-Json
    $after=Get-Content "$d/qa-$tag-$role/slot.json" -Raw|ConvertFrom-Json
    if(Compare-Object $before $after -Property File,SHA256){throw 'Native save changed'}
    if($role -ceq 'Host' -and (Get-FileHash "$d/qa-$pre-Host/deposit-ledger.bin").Hash -cne (Get-FileHash "$d/qa-$tag-Host/deposit-ledger.bin").Hash){throw 'Host ledger changed'}
    $log
}
foreach($role in 'Host','Join'){
    $old=Unchanged $pre $role;$new=Unchanged $stale $role
    $oldReject=[regex]::Matches($old,"STASH REJECT role=$role total=(\d+)")
    $newReject=[regex]::Matches($new,"STASH REJECT role=$role total=(\d+)")
    $n=if($oldReject.Count){[long]$oldReject[$oldReject.Count-1].Groups[1].Value}else{0}
    if(!$newReject.Count -or [long]$newReject[$newReject.Count-1].Groups[1].Value -ne $n+1){throw 'Missing individual stale-packet rejection'}
}
@{Result='PASS';Tag=$stale;Session=$replay.CurrentSession;HostPills=1;JoinPills=0;StashRevision=2}|ConvertTo-Json|Set-Content "$d/deposit-stale-packets.json"
if($VerifyReplayTag){return}
$shortcut=Stage 'shortcut'
$old=Unchanged $stale Host;$new=Unchanged $shortcut Host;$null=Unchanged $shortcut Join
if(!$new.StartsWith($old,[StringComparison]::Ordinal) -or $new.Substring($old.Length) -notmatch 'DEPOSIT REFUSED OR HELD' -or $new.Substring($old.Length) -match 'DEPOSIT (INTENT|REMOVED|COMMITTED) id='){throw 'Actual shortcut did not yield a clean refusal'}
@{Result='PASS';Tag=$shortcut;Activation='Ctrl+Alt+Insert';HostPills=1;JoinPills=0;StashRevision=2}|ConvertTo-Json|Set-Content "$d/deposit-shortcut.json"
