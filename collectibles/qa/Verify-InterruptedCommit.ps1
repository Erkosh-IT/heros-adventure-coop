param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Reload,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Winner
)
$ErrorActionPreference='Stop'
$dir=Join-Path (Resolve-Path $Run) 'results'
$proof=& "$PSScriptRoot/Verify-NativePair.ps1" -Run $Run -Key '1301/11' -Before $Before -After $After
$actor=if($Winner -eq 'Host'){0}else{1}
$old=@($proof.Clients|Where-Object Role -ceq $Winner)[0]
$cut=Get-Content "$dir/committed-cut-$Winner-$($old.PID).json" -Raw|ConvertFrom-Json
if($cut.Key -cne $proof.Key -or $cut.BeforeTag -cne $Before -or $cut.Winner -cne $Winner -or
    $cut.WinnerPID -ne $old.PID -or $cut.Candidate -cne '6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350'){throw 'Unexpected cut witness'}
$prior=Get-Content "$dir/$After-$Winner-process-*.json" -Raw|ConvertFrom-Json
$new=Get-Content "$dir/$Reload-$Winner-process-*.json" -Raw|ConvertFrom-Json
if($new.PID -eq $old.PID -or $new.Account -cne $prior.Account -or $new.Profile -cne $prior.Profile -or
    $new.Attempt -le $prior.Attempt -or [datetimeoffset]::Parse($cut.Utc) -ge [datetimeoffset]::Parse($new.StartedUtc)){throw 'Expected fresh winner after termination'}
$exitCodes=@(Get-ChildItem $dir -File -Filter "*-$Winner-exit-$($prior.Attempt).txt"|ForEach-Object {(Get-Content $_.FullName -Raw).Trim()}|Select-Object -Unique)
if($exitCodes.Count -ne 1 -or $exitCodes[0] -notmatch '^exit=(?!0 )-?\d+ '){throw 'Missing controlled nonzero exit'}
foreach($role in 'Host','Join'){
    $pre=@($proof.Clients|Where-Object Role -ceq $role)[0]
    $row=@($cut.Clients|Where-Object Role -ceq $role)[0]
    $leaf=$role.ToLowerInvariant()+'.json'
    $journal=Get-Content "$dir/qa-$Reload-$role/coop-pickup/$($row.Campaign)/$leaf" -Raw|ConvertFrom-Json
    $expected=if($role -ceq $Winner){2}else{4}
    $allowedPhase=if($role -ceq 'Join' -and $Winner -ceq 'Join'){@(1,2)}else{@(2)}
    if($row.PID -ne $pre.PID -or $row.Receipt -cne $old.Receipt -or $row.Count -ne $pre.After -or
        $journal.Receipt.ToString() -cne $old.Receipt -or $journal.Phase -notin $allowedPhase -or $journal.Native -ne $expected -or
        $journal.Winner -ne $actor -or $row.Native -ne $expected){throw "$role committed receipt mismatch"}
    if($role -ceq $Winner){
        $hashes=Get-Content "$dir/qa-$Reload-$role/slot.json" -Raw|ConvertFrom-Json
        foreach($file in 'SaveObjectMapManager.save','SaveObjectPlayerTeam.save'){
            $checks=@($row.Slot|Where-Object File -ceq $file)
            $against=@($hashes|Where-Object File -ceq $file)
            if($checks.Count -ne 1 -or $against.Count -ne 1 -or $checks[0].SHA256 -cne $against[0].SHA256){throw "Winner $file differs from pre-award slot"}
        }
    }
}
$log=[IO.File]::ReadAllText("$dir/$Reload-$Winner-LogOutput.log")
$reads=[regex]::Matches($log,"COLLECTIBLE QA state utc=\S+ pid=$($new.PID) frame=\d+ map=1301 grid=[^\r\n]+? item=23204 count=(?<count>\d+) story=False control=True building=11 name=xianglu1_2_2 exact=True picked=(?<flag>True|False)")
if(!$reads.Count -or $log -notmatch "PICKUP READY actor=$actor map=1301 building=11 item=23204 quantity=2 phase=(?:Reserved|Collected)" -or
    $log -match 'PICKUP GRANTED[^\r\n]+key=1301/11|COLLECTIBLE QA (?:before|after)-mark [^\r\n]+map=1301 building=11\b'){throw 'Missing clean restore or repeated native grant'}
foreach($read in $reads){if([int]$read.Groups['count'].Value -ne $old.Before -or $read.Groups['flag'].Value -cne 'False'){throw 'Expected old native slot on reload'}}
[pscustomobject]@{CrashSafeExactlyOnce='FAIL';Reason='Committed reward absent from restored pre-award native slot';Key=$proof.Key
    Winner=$Winner;OldPID=$old.PID;NewPID=$new.PID;Exit=$exitCodes[0];Before=$old.Before;AfterGrant=$old.After;AfterReload=$old.Before
    PickedAfterReload=$false;Receipt=$old.Receipt;HostCommitted=$true;WinnerReceiptGranted=$true
    HoldObserved=($log -match 'PICKUP HOLD key=1301/11 winner loaded a save without its verified pickup')
    RepeatClickObserved=($log -match "PICKUP CLICK actor=$actor [^\r\n]*key=1301/11")}
