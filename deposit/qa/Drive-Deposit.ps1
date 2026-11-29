param([Parameter(Mandatory)][string]$Run,[switch]$ResumeInitial,[ValidatePattern('^\d{3}$')][string]$FreshStage,
    [ValidatePattern('^\d{3}$')][string]$EmptyStage)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$out="$r/results"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or (Get-FileHash "$r/release/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Candidate or lab mismatch'}
$queued=@(Get-ChildItem "$r/commands" -Filter '*.txt')
$failedFocus=$queued.Count -eq 2 -and (Test-Path "$out/stash-002-Host-waitready-error.txt") -and
    (Select-String -LiteralPath "$out/stash-002-Host-waitready-error.txt" -SimpleMatch 'Wrong foreground window' -Quiet) -and
    (Get-Content "$out/002.status" -Raw).Trim() -ceq 'Recovery operation failed Host 002 waitready'
if($queued.Count -and !($ResumeInitial -and ($queued.Count -eq 1 -or $failedFocus) -and $queued[0].Name -ceq '001.txt') -and !($FreshStage -and ($queued[-1].BaseName -ceq $FreshStage -or $queued[-1].BaseName -ceq $EmptyStage))){throw 'Fresh initial checkpoint or untouched failed focus stage required'}
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
function CheckBoot {
    $now=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
    if($now.RecordId -ne $boot.BootRecord -or $now.TimeCreated.ToUniversalTime().ToString('o') -ne $boot.BootUTC){throw 'Physical host rebooted: stop testing'}
}
$snap='Host arm91 snapshot,Join arm91 snapshot,Host wait 2000,Host info,Join info,Host op92 export,Join op92 export'
function Stage([string]$commands,[switch]$Deposit){
    CheckBoot
    if($Deposit){
        $latest=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
        'deposit'|Set-Content ("$r/control/stash-operation-{0:D3}.txt" -f (1+[int]$latest.BaseName))
        $commands="Host op92 waitready,$commands"
    }
    $t=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $r -Lines $commands
    $end=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$out/$t.status")){
        if((Test-Path "$out/done.txt") -or [datetime]::UtcNow -gt $end){throw "Stage $t did not complete"}
        Start-Sleep 2
    }
    if((Get-Content "$out/$t.status" -Raw).Trim() -cne 'OK'){throw "Stage $t failed"}
    $t
}
function RoleState($tag,$role,$pills,$revision){
    $dir="$out/qa-$tag-$role"
    $build=Get-Content "$dir/build.json" -Raw|ConvertFrom-Json
    $log=[IO.File]::ReadAllText("$out/$tag-$role-LogOutput.log")
    $state=($log -split '\r?\n'|Where-Object {$_ -match "COLLECTIBLE QA state .* pid=$($build.PID) .*map=1301 "}|Select-Object -Last 1)
    $stash=($log -split '\r?\n'|Where-Object {$_ -cmatch "STASH VIEW role=$role "}|Select-Object -Last 1)
    $slots=Get-Content "$dir/slot.json" -Raw|ConvertFrom-Json
    $rows=if($revision -eq 1){0}else{1}
    $campaign=[guid](Get-Content "$r/control/campaign.txt" -Raw).Trim()
    if($build.CandidateSHA256 -cne $lab.Candidate -or $build.Profile -cne "C:\Users\Hero$role" -or
        $state -cnotmatch "item=23204 count=$pills .*building=11 .*exact=True .*pills=$pills " -or
        $stash -cnotmatch "campaign=$($campaign.ToString('N')) session=([0-9a-f]{32}) connected=True revision=$revision rows=$rows fault=\s*$" -or
        $slots.Count -ne 16 -or @($slots.File|Sort-Object -Unique).Count -ne 16){throw "Native checkpoint or stash differs $tag $role"}
    $session=$Matches[1]
    $itemLabel=if($lab.Candidate -ceq '58E85962B53B803B4A707AFD38DB347E468309696329CBC398D918D9D00177F8'){'23204'}else{'Revival Pill'}
    if($revision -eq 2 -and $log -cnotmatch "STASH DISPLAY role=$role text=Team stash [^\r\n]*$itemLabel\s+\u00D7\s+1\s+[^\r\n]*rev 2"){throw "Missing one-pill HUD text $tag $role"}
    [pscustomobject]@{PID=$build.PID;Session=$session;Slots=$slots;Log=$log;Tag=$tag;Pills=$pills}
}
function Pair($tag,$hostPills,$rev){
    $h=RoleState $tag Host $hostPills $rev
    $j=RoleState $tag Join 0 $rev
    if($h.PID -eq $j.PID -or $h.Session -cne $j.Session){throw "No matching pair $tag"}
    [pscustomobject]@{Host=$h;Join=$j}
}
function SameSlot($left,$right){if(Compare-Object $left.Slots $right.Slots -Property File,SHA256){throw 'Unexpected manual slot change'}}
$start=if($FreshStage){
    $end=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$out/$FreshStage.status")){if([datetime]::UtcNow -gt $end -or (Test-Path "$out/done.txt")){throw 'Startup unavailable'};Start-Sleep 2}
    if((Get-Content "$out/$FreshStage.status" -Raw).Trim() -cne 'OK'){throw 'Startup failed'}
    $FreshStage
}elseif($ResumeInitial){
    $end=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$out/001.status")){if([datetime]::UtcNow -gt $end -or (Test-Path "$out/done.txt")){throw 'Initial stage unavailable'};Start-Sleep 2}
    if((Get-Content "$out/001.status" -Raw).Trim() -cne 'OK'){throw 'Initial stage failed'}
    '001'
}else{Stage "Host op92 menus,Join op92 menus,Host wait 3500,$snap"}
$null=Pair $start 0 1
$empty=if($EmptyStage){
    if([int]$EmptyStage -le [int]$FreshStage -or (Get-Content "$out/$EmptyStage.status" -Raw).Trim() -cne 'OK'){throw 'Invalid prior refused stage'}
    $EmptyStage
}else{Stage "Host wait 1000,$snap" -Deposit}
$emptyPair=Pair $empty 0 1
if($emptyPair.Host.Log -notmatch 'DEPOSIT BAG .* pills=0 ' -or $emptyPair.Host.Log -notmatch 'DEPOSIT REFUSED OR HELD' -or $emptyPair.Host.Log -match 'DEPOSIT INTENT id='){throw 'Unsafe or unobserved zero-inventory response'}
$reason=if($emptyPair.Host.Log -match 'DEPOSIT REFUSED OR HELD Expected unchanged native Save0 and one two-pill stack'){'PASS'}else{'UNVERIFIED: request held by an earlier eligibility guard'}
@{CountValidation=$reason;HostPills=0;StashRevision=1;Tag=$empty}|ConvertTo-Json|Set-Content "$out/empty-inventory-$empty.json"
$first=Stage "Host op92 click,Host wait 2000,$snap"
$null=Pair $first 2 1
$written=Stage "Host op92 save,Join op92 save,$snap"
$restart='Host close,Join close'
if(Test-Path "$r/control/Retain-PreimageGuest.ps1"){
    $written|Set-Content "$r/control/retained-from.txt"
    'retain'|Set-Content ("$r/control/stash-operation-{0:D3}.txt" -f (1+[int]$written))
    $restart+=',Host op92 waitready'
}
$loaded=Stage "$restart,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 4500,$snap"
$consumed=foreach($role in 'Host','Join'){Get-Content "$out/qa-$written-$role/personal-requests.json" -Raw|ConvertFrom-Json}
$consumed|ConvertTo-Json -Depth 4|Set-Content "$out/asymmetric-consumed-$written.json"
& "$r/verifiers/Verify-PersonalAsymmetricReload.ps1" -Run $r -Before $empty -First $first -Saved $written -Reload $loaded
$before=Pair $loaded 2 1
$saved=Stage "Host wait 10000,$snap" -Deposit
$applied=Pair $saved 1 1
$rx=[regex]::Match($applied.Host.Log,'DEPOSIT SAVED id=([a-f0-9]{32}) process=([a-f0-9]{32}) pills=1 bag=([A-Fa-f0-9]{64}) slot=([A-Fa-f0-9]{64}) freshReloadRequired=True')
if(!$rx.Success -or $applied.Host.PID -ne $before.Host.PID){throw 'No linked native removal + complete saved generation'}
$id=$rx.Groups[1].Value;$origin=$rx.Groups[2].Value
foreach($phase in 'INTENT','REMOVED'){if([regex]::Matches($applied.Host.Log,"DEPOSIT $phase id=$id process=$origin ").Count -ne 1){throw "Missing unique $phase"}}
SameSlot $before.Join $applied.Join
$committed=Stage "Host close,Host restart,Host op92 menus,Host wait 4500,$snap"
$complete=Pair $committed 1 2
$commitRx=[regex]::Match($complete.Host.Log,"DEPOSIT COMMITTED id=$id process=([a-f0-9]{32}) pills=1 bag=$($rx.Groups[3].Value) slot=$($rx.Groups[4].Value)")
if(!$commitRx.Success -or $commitRx.Groups[1].Value -ceq $origin -or $complete.Host.PID -eq $applied.Host.PID -or $complete.Join.PID -ne $before.Join.PID){throw 'No verified fresh native commit'}
SameSlot $applied.Host $complete.Host;SameSlot $before.Join $complete.Join
$retry=Stage "Host wait 1500,$snap" -Deposit
$repeated=Pair $retry 1 2
if($repeated.Host.Log -match 'DEPOSIT REMOVED id='){throw 'Repeated removal after commit'}
$again=Stage "Join close,Join restart,Join op92 menus,Host wait 4500,$snap"
$joined=Pair $again 1 2
if($joined.Join.PID -eq $complete.Join.PID){throw 'Join did not reconnect in a fresh process'}
$final=Stage "Host close,Host restart,Host op92 menus,Host wait 4500,$snap"
$restored=Pair $final 1 2
if($restored.Host.PID -eq $complete.Host.PID){throw 'Host did not restore the committed ledger'}
foreach($p in $repeated,$joined,$restored){SameSlot $complete.Host $p.Host;SameSlot $before.Join $p.Join}
@{Candidate=$lab.Candidate;Campaign=(Get-Content "$r/control/campaign.txt" -Raw).Trim();Transaction=$id;Empty=$empty;Preimage=$loaded;Saved=$saved;Committed=$committed;Repeated=$retry;JoinRestart=$again;HostRestart=$final;HostPills=1;JoinPills=0;StashPills=1;Revision=2}|ConvertTo-Json|Set-Content "$out/deposit-native-readback.json"
