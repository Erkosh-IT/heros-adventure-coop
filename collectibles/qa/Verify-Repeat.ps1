param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('1301/11','1400/6')][string]$Key,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
    [ValidateSet('Host','Join')][string[]]$Roles=@('Host','Join')
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Run).Path
if([int]$After -le [int]$Before){throw 'Incorrect capture order'}
$map,$building=$Key.Split('/')
$commands=Get-Content "$root/commands/$After.txt"
$events=Get-Content "$root/results/events.txt"
$clients=foreach($role in $Roles){
    $early=[IO.File]::ReadAllText("$root/results/$Before-$role-LogOutput.log")
    $late=[IO.File]::ReadAllText("$root/results/$After-$role-LogOutput.log")
    if(!$late.StartsWith($early,[StringComparison]::Ordinal)){throw "$role process changed"}
    $proc=Get-Content "$root/results/$After-$role-process-*.json" -Raw | ConvertFrom-Json
    $pattern="COLLECTIBLE QA state utc=\S+ pid=$($proc.PID) frame=\d+ map=$map grid=[^\r\n]+? item=\d+ count=(?<count>\d+) story=False control=True building=$building name=\S+ exact=True picked=True pills=(?<pills>\d+) centipedes=(?<centipedes>\d+)[^\r\n]*? topLeft=\((?<x>\d+),(?<y>\d+)\)"
    $beforeReads=[regex]::Matches($early,$pattern)
    $delta=$late.Substring($early.Length)
    $afterReads=[regex]::Matches($delta,$pattern)
    if(!$beforeReads.Count -or !$afterReads.Count -or $delta -match "PICKUP (?:GRANTED|RESERVED|COMMITTED|EMPTY)[^\r\n]+key=$Key\b|COLLECTIBLE QA (?:before|after)-mark pid=$($proc.PID) frame=\d+ map=$map building=$building\b"){
        throw "$role lacks collected observations or applied an additional transaction"
    }
    $prior=$beforeReads[$beforeReads.Count-1]
    $click="$role click $($prior.Groups['x'].Value) $($prior.Groups['y'].Value)"
    if($click -cnotin $commands -or !($events -cmatch (" "+$After+" "+[regex]::Escape($click)+'$'))){throw "$role lacks an executed input at the observed object position"}
    foreach($r in $afterReads){foreach($field in 'count','pills','centipedes'){
        if($r.Groups[$field].Value -cne $prior.Groups[$field].Value){throw "$role inventory changed on repeat"}
    }}
    [pscustomobject]@{Role=$role;PID=$proc.PID;Input=$click;Count=[int]$prior.Groups['count'].Value;Picked=$true;Log="$After-$role-LogOutput.log"}
}
[pscustomobject]@{Result='PASS';Scope='Ordinary repeat input at the projected collected object; native bags and flags read back';Key=$Key;Clients=$clients}
