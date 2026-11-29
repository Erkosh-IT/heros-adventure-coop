param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
    [Parameter(Mandatory)][ValidateSet('1301/11','1400/6')][string]$Key,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Reload
)
$ErrorActionPreference='Stop'
if([int]$Reload -le [int]$Before){throw 'Incorrect capture order'}
$dir=Join-Path (Resolve-Path -LiteralPath $Run) 'results'
$map,$building=$Key.Split('/')
$actor=if($Role -eq 'Host'){0}else{1}
$item,$quantity=if($map -eq '1301'){23204,2}else{27103,1}
$old=Get-Content "$dir/$Before-$Role-process-*.json" -Raw|ConvertFrom-Json
$new=Get-Content "$dir/$Reload-$Role-process-*.json" -Raw|ConvertFrom-Json
if($old.Account -cne "Hero$Role" -or $new.Account -cne $old.Account -or $old.Profile -cne "C:\Users\Hero$Role" -or
    $new.Profile -cne $old.Profile -or $old.PID -eq $new.PID -or $new.Attempt -le $old.Attempt){throw 'Expected restarted test winner'}
$state="COLLECTIBLE QA state utc=\S+ pid={0} frame=\d+ map=$map grid=[^\r\n]+? item=$item count=(?<count>\d+) story=False control=True building=$building name=\S+ exact=True picked=(?<picked>True|False)"
$prior=[regex]::Matches([IO.File]::ReadAllText("$dir/$Before-$Role-LogOutput.log"),($state -f $old.PID))
if(!$prior.Count -or $prior[$prior.Count-1].Groups['picked'].Value -cne 'False'){throw 'Missing untouched pre-trial native read'}
$start=[int]$prior[$prior.Count-1].Groups['count'].Value
$expected=$start+$quantity
$export="$dir/qa-$Reload-$Role"
$witness=Get-Content "$export/collectible-qa.cut-$($old.PID).txt" -Raw
if($witness -notmatch "^after-original-native-mark-before-return utc=(?<time>\S+) pid=$($old.PID) frame=\d+ map=$map building=$building item=$item count=$expected picked=True$"){
    throw 'Missing flushed native boundary witness'
}
$cut=[datetimeoffset]::Parse($Matches.time)
if($cut -ge [datetimeoffset]::Parse($new.StartedUtc)){throw 'Reload must follow the interruption'}
$exits=@(Get-ChildItem $dir -File -Filter "*-$Role-exit-$($old.Attempt).txt")
$abnormal=@($exits|Where-Object {(Get-Content $_.FullName -Raw) -match '^exit=(?!0 )-?\d+ '})
if(!$abnormal.Count){throw 'Missing observed nonzero exit from interrupted game'}
$text=[IO.File]::ReadAllText("$dir/$Reload-$Role-LogOutput.log")
$reads=[regex]::Matches($text,($state -f $new.PID))
if(!$reads.Count -or $text -notmatch 'Loading \[Hero.s Adventure Co-op Diagnostics 0\.9\.1\]' -or
    $text -notmatch "PICKUP READY actor=$actor map=$map building=$building item=$item quantity=$quantity phase=Reserved" -or
    $text -notmatch "PICKUP HOLD key=$Key uncertain native grant" -or
    $text -match "PICKUP GRANTED[^\r\n]+key=$Key\b|COLLECTIBLE QA (?:before|after)-mark pid=$($new.PID) frame=\d+ map=$map building=$building\b"){throw 'Missing interrupted-grant quarantine, or observed second native application'}
foreach($read in $reads){
    if([int]$read.Groups['count'].Value -ne $start -or $read.Groups['picked'].Value -cne 'False'){throw 'Native restore differs from pre-trial state'}
}
$leaf=if($map -eq '1301'){"$($Role.ToLowerInvariant()).json"}else{"map-$map-building-$building-$($Role.ToLowerInvariant()).json"}
$receipts=@(Get-ChildItem "$export/coop-pickup" -Recurse -Filter $leaf -File|ForEach-Object {
    Get-Content $_.FullName -Raw|ConvertFrom-Json
}|Where-Object {$_.Actor -eq $actor -and $_.Winner -eq $actor -and $_.Phase -eq 1 -and $_.Native -eq 1 -and $_.Intent -and $_.Before -eq $start})
if($receipts.Count -ne 1){throw 'Expected a unique durable Granting receipt for this winner'}
$click=[regex]::IsMatch($text,"PICKUP CLICK actor=$actor [^\r\n]*key=$Key\b")
[pscustomobject]@{CrashSafeExactlyOnce='FAIL';Role=$Role;Key=$Key;KilledPID=$old.PID;ReloadedPID=$new.PID
    Before=$start;AfterNativeAward=$expected;CountAfterReload=$start;PickedAfterReload=$false
    UncertainGrantWithheld=$true;RepeatClickObserved=$click;Receipt=$receipts[0].Receipt
    Exit=(Get-Content $abnormal[0].FullName -Raw).Trim();Witness="qa-$Reload-$Role/collectible-qa.cut-$($old.PID).txt";RecoveryLog="$Reload-$Role-LogOutput.log"}
