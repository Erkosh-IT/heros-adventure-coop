param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Moving,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$SHA256,
    [Parameter(Mandatory)][ValidatePattern('^\d+,\d+$')][string]$OriginCell,
    [Parameter(Mandatory)][ValidatePattern('^\d+,\d+$')][string]$StopCell,
    [Parameter(Mandatory)][ValidatePattern('^\d+,\d+$')][string]$ReceiverCell,
    [ValidatePattern('^\d+,\d+$')][string]$RequestedCell
)
$ErrorActionPreference='Stop'
if([int]$Before -ge [int]$After -or $OriginCell -ceq $StopCell){throw 'Moving interval required'}
if(!$RequestedCell){$RequestedCell=$StopCell}
$r=(Resolve-Path -LiteralPath $Run).Path
$dir=Join-Path $r results
$view=if($Moving -ceq 'Host'){'Join'}else{'Host'}
$base=& "$PSScriptRoot/../../collectibles/qa/Verify-RemoteWalk.ps1" -Run $r -Moving $Moving -Before $Before -After $After
function Grid($xy){$x,$y=$xy.Split(',');return "($x, $y, 0)"}
$start=Grid $OriginCell;$stop=Grid $StopCell;$fixed=Grid $ReceiverCell
if($base.NativeStart -cne $start -or $base.NativeAndRemoteStop -cne $stop -or $base.FixedReceiverGrid -cne $fixed){throw 'Pose pair did not reach the specified native start/stop/receiver cells'}
$old=$SHA256 -ceq '6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350'
$version=if($old){'0.9.1'}else{'0.9.3'}
$logs=@{}
foreach($role in $Moving,$view){
    $id=if($role -ceq $Moving){$base.MovingPID}else{$base.ObserverPID}
    if($old){
        $deploy=@(Get-Content -LiteralPath "$dir/candidate-$SHA256.json" -Raw|ConvertFrom-Json|ForEach-Object {$_}|Where-Object { $_.Role -ceq $role -and $_.Next -ceq $SHA256 })
        if($deploy.Count -ne 1){throw 'Archived deployment evidence missing'}
    }else{
        foreach($tag in $Before,$After){
            $build=Get-Content -LiteralPath "$dir/qa-$tag-$role/build.json" -Raw|ConvertFrom-Json
            if($build.CandidateSHA256 -cne $SHA256 -or $build.Role -cne $role -or $build.Profile -cne "C:\Users\Hero$role" -or $build.PID -ne $id){throw 'Per-process candidate or profile mismatch'}
        }
    }
    $early=[IO.File]::ReadAllText("$dir/$Before-$role-LogOutput.log")
    $late=[IO.File]::ReadAllText("$dir/$After-$role-LogOutput.log")
    if(!$early.Contains("Loading [Hero's Adventure Co-op Diagnostics $version]") -or !$late.StartsWith($early,[StringComparison]::Ordinal)){throw 'Runtime version or process interval changed'}
    $logs[$role]=$late.Substring($early.Length)
}
$m=$logs[$Moving]
$walk="COLLECTIBLE QA stock-walk pid=$($base.MovingPID) map=1400 from=$start destination=($RequestedCell)"
$at=$m.IndexOf($walk,[StringComparison]::Ordinal)
if($at -lt 0){throw 'Requested native route was never dispatched from the expected cell'}
$gridRead='COLLECTIBLE QA state utc=\S+ pid={0} frame=\d+ map=1400 grid=(?<cell>\([^)]+\)) item=27103 count=\d+ story=(?:True|False) control=(?:True|False) building=6 name=guanmu2_34_5 exact=True'
$steps=[regex]::Matches($m.Substring($at),($gridRead -f $base.MovingPID))
if(!@($steps|Where-Object {$_.Groups['cell'].Value -ceq $stop}).Count){throw 'Native mover did not reach the specified stop after dispatch'}
$receiver=[regex]::Matches($logs[$view],($gridRead -f $base.ObserverPID))
if(!$receiver.Count -or @($receiver|Where-Object {$_.Groups['cell'].Value -cne $fixed}).Count){throw 'Independent native reads do not confirm the stationary receiver'}
[pscustomobject]@{Result='PASS';Version=$version;Candidate=$SHA256;Moving=$Moving;MovingPID=$base.MovingPID;Observing=$view;ObserverPID=$base.ObserverPID
    Origin=$start;Requested=$RequestedCell;ConfirmedStop=$stop;FixedReceiver=$fixed;ReceiverObservations=$receiver.Count;WalkClip=$base.WalkClip;IdleClip=$base.IdleClip;Before=$Before;After=$After}
