param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Moving,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Run).Path
$watch=if($Moving -ceq 'Host'){'Join'}else{'Host'}
function Delta($role){
    $start=[IO.File]::ReadAllText("$root/results/$Before-$role-LogOutput.log")
    $end=[IO.File]::ReadAllText("$root/results/$After-$role-LogOutput.log")
    if(!$end.StartsWith($start,[StringComparison]::Ordinal)){throw "$role process changed"}
    $end.Substring($start.Length)
}
$input=Delta $Moving
$player=Get-Content "$root/results/$After-$Moving-process-*.json" -Raw|ConvertFrom-Json
$observer=Get-Content "$root/results/$After-$watch-process-*.json" -Raw|ConvertFrom-Json
if($player.PID -eq $observer.PID -or $player.Account -cne "Hero$Moving" -or $observer.Account -cne "Hero$watch"){throw 'Independent accounts and games required'}
if($input -notmatch "COLLECTIBLE QA stock-walk pid=$($player.PID) map=1400 from=(?<origin>\([^\r\n)]+\)) destination="){throw 'Missing native pathfinding input'}
$origin=$Matches.origin
$view=Delta $watch
$pattern='CHARACTER POSE gen=(?<gen>\d+) map=1400 pose=(?<pose>walk|idle) face=\w+ flipX=\w+ clip=(?<clip>\w+) grid=(?<grid>\([^\r\n)]+\)) localGrid=(?<local>\([^\r\n)]+\))'
$poses=[regex]::Matches($view,$pattern)
foreach($walk in $poses){
    if($walk.Groups['pose'].Value -cne 'walk' -or $walk.Groups['clip'].Value -cnotmatch '_walk$'){continue}
    $local=$walk.Groups['local'].Value
    $seq=$walk.Groups['gen'].Value
    foreach($idle in $poses){
        $grid=$idle.Groups['grid'].Value
        if($idle.Index -le $walk.Index -or $idle.Groups['pose'].Value -cne 'idle' -or
            $idle.Groups['clip'].Value -cnotmatch '_stand\d*$' -or $idle.Groups['gen'].Value -cne $seq -or
            $idle.Groups['local'].Value -cne $local -or $grid -ceq $origin){continue}
        if($input -notmatch ("COLLECTIBLE QA state utc=\S+ pid="+$player.PID+" frame=\d+ map=1400 grid="+[regex]::Escape($grid))){continue}
        $between=$view.Substring($walk.Index,$idle.Index-$walk.Index)
        if(@([regex]::Matches($between,' localGrid=(\([^\r\n)]+\))')|Where-Object {$_.Groups[1].Value -cne $local}).Count){continue}
        return [pscustomobject]@{Result='PASS';Moving=$Moving;MovingPID=$player.PID;Observing=$watch;ObserverPID=$observer.PID
            FixedReceiverGrid=$local;NativeStart=$origin;NativeAndRemoteStop=$grid;WalkClip=$walk.Groups['clip'].Value
            IdleClip=$idle.Groups['clip'].Value;InputLog="$After-$Moving-LogOutput.log";ReceiverLog="$After-$watch-LogOutput.log"}
    }
}
throw 'Missing matching native movement, fixed receiver and remote walk-to-idle interval'
