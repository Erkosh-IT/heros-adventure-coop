param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$result=Join-Path (Resolve-Path -LiteralPath $Run).Path 'results'
$cases=Get-Content -LiteralPath "$result/stash-cases.json" -Raw|ConvertFrom-Json
$before=[string]$cases.HostBack
$after=[string]$cases.Stale
if($before -cnotmatch '^\d{3}$' -or $after -cnotmatch '^\d{3}$' -or [int]$after -le [int]$before){throw 'Missing ordered HostBack and Stale captures'}
$replay=Get-Content -LiteralPath "$result/stash-relay-replay-$after.json" -Raw|ConvertFrom-Json
if($replay.Stage -cne $after -or $replay.OldSession -cnotmatch '^[0-9a-f]{32}$' -or
    $replay.CurrentSession -cnotmatch '^[0-9a-f]{32}$' -or $replay.CurrentSession -ceq $replay.OldSession -or
    $replay.HostPID -eq $replay.PreviousHostPID -or $replay.JoinPID -ne $replay.PreviousJoinPID -or
    $replay.HostPort -ne 32182 -or $replay.DownstreamSourcePort -ne 32183 -or
    $replay.ReadLength -ne 96 -or $replay.StateLength -ne 105 -or
    $replay.ReadSHA256 -cnotmatch '^[0-9A-F]{64}$' -or $replay.StateSHA256 -cnotmatch '^[0-9A-F]{64}$'){
    throw 'Incomplete relay evidence for a Host restart with an unchanged Join'
}
function Capture($stage,$role){
    $lines=Get-Content -LiteralPath "$result/qa-$stage-$role/stash-log.txt"
    $view=@($lines|Where-Object {$_ -cmatch "STASH VIEW role=$role "})[-1]
    if(!$view -or $view -cnotmatch "STASH VIEW role=$role campaign=(?<campaign>[a-f0-9]{32}) session=$($replay.CurrentSession) connected=True revision=1 rows=0 fault=\s*$"){throw "$stage $role full connected state missing"}
    $campaign=$Matches.campaign
    $reject=@($lines|Where-Object {$_ -cmatch "STASH REJECT role=$role total="}|Select-Object -Last 1)
    $count=0L
    if($reject.Count -eq 1){
        if($reject[0] -cnotmatch 'total=(\d+)\s*$'){throw 'Malformed rejection counter'}
        $count=[long]$Matches[1]
    }
    [pscustomobject]@{Campaign=$campaign;Rejected=$count}
}
$roles=@(foreach($role in 'Host','Join'){
    $a=Capture $before $role
    $b=Capture $after $role
    if($a.Campaign -cne $b.Campaign -or ($b.Rejected-$a.Rejected) -ne 1){throw "$role expected exactly one new rejected packet"}
    [pscustomobject]@{Role=$role;Campaign=$a.Campaign;Before=$a.Rejected;After=$b.Rejected}
})
if($roles[0].Campaign -cne $roles[1].Campaign){throw 'Campaign mismatch'}
[pscustomobject]@{Result='PASS';Stage=$after;Session=$replay.CurrentSession;Roles=$roles;Trace="stash-relay-replay-$after.json"}
