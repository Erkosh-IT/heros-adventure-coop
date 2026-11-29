param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('1301/11','1400/6')][string]$Key,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Reload
)
$ErrorActionPreference='Stop'
if([int]$Reload -le [int]$After){throw 'Reload must follow the observed native award'}
$award=& "$PSScriptRoot/Verify-NativePair.ps1" -Run $Run -Key $Key -Before $Before -After $After
$map,$building=$Key.Split('/')
$dir=Join-Path (Resolve-Path -LiteralPath $Run) 'results'
$clients=foreach($initial in $award.Clients){
    $role=$initial.Role
    $old=Get-Content "$dir/$After-$role-process-*.json" -Raw|ConvertFrom-Json
    $new=Get-Content "$dir/$Reload-$role-process-*.json" -Raw|ConvertFrom-Json
    if($old.PID -eq $new.PID -or $old.Account -cne $new.Account -or $old.Profile -cne $new.Profile -or
        $new.Attempt -le $old.Attempt -or [datetimeoffset]::Parse($new.StartedUtc) -le [datetimeoffset]::Parse($old.StartedUtc)){
        throw "$role expected a new game in the same profile"
    }
    $save=Get-Content "$dir/native-save-$role-$($old.PID).json" -Raw|ConvertFrom-Json
    if($save.Map -ne $map -or $save.Building -ne $building -or $save.PID -ne $old.PID -or
        $save.Role -cne $role -or $save.BeforeMapSHA256 -cnotmatch '^[0-9A-F]{64}$' -or
        $save.AfterMapSHA256 -cnotmatch '^[0-9A-F]{64}$' -or $save.AfterMapSHA256 -ceq $save.BeforeMapSHA256 -or
        [datetimeoffset]::Parse($save.ModifiedUtc) -ge [datetimeoffset]::Parse($new.StartedUtc)){throw "$role missing prior manual save"}
    $log=[IO.File]::ReadAllText("$dir/$Reload-$role-LogOutput.log")
    if($log -notmatch 'Loading \[Hero.s Adventure Co-op Diagnostics 0\.9\.1\]' -or
        $log -notmatch "PICKUP READY actor=[01] map=$map building=$building item=$($award.Item) quantity=$($award.Quantity) phase=(?:Collected|Reserved)\b" -or
        $log -match "COLLECTIBLE QA (?:before|after)-mark pid=$($new.PID) frame=\d+ map=$map building=$building\b" -or
        $log -match "PICKUP (?:GRANTED|EMPTY|RESERVED|HOLD|DISABLED)[^\r\n]*key=$Key\b"){throw "$role unexpected receipt or reapplication during load"}
    $pattern="COLLECTIBLE QA state utc=\S+ pid=$($new.PID) frame=(?<frame>\d+) map=$map grid=[^\r\n]+? item=$($award.Item) count=(?<count>\d+) story=False control=True building=$building name=\S+ exact=True picked=(?<picked>True|False) pills=(?<pills>\d+) centipedes=(?<centipedes>\d+)"
    $reads=[regex]::Matches($log,$pattern)
    if(!$reads.Count){throw "$role missing post-load native inventory and building evidence"}
    $other=if($Key -eq '1301/11'){'centipedes'}else{'pills'}
    foreach($read in $reads){
        if($read.Groups['picked'].Value -cne 'True' -or [int]$read.Groups['count'].Value -ne $initial.After -or
            [int]$read.Groups[$other].Value -ne $initial.OtherItemCount){throw "$role native inventory or collected flag disagrees on load"}
    }
    [pscustomobject]@{Role=$role;BeforePID=$old.PID;AfterPID=$new.PID;Inventory=$initial.After;Picked=$true
        OtherItemCount=$initial.OtherItemCount;FirstControllableFrame=[int]$reads[0].Groups['frame'].Value
        BeforeMapSHA256=$save.BeforeMapSHA256;AfterMapSHA256=$save.AfterMapSHA256;Log="$Reload-$role-LogOutput.log"}
}
[pscustomobject]@{Result='PASS';Key=$Key;Receipt=$award.Clients[0].Receipt;Clients=$clients}
