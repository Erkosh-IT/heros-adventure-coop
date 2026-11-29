param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Before,[Parameter(Mandatory)][string]$After)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
$rows=@{};$delta=@{}
foreach($a in 'Host','Join'){
 $old=Get-Content "$b/stash98-$Before-$a/readback.json" -Raw|ConvertFrom-Json
 $new=Get-Content "$b/stash98-$After-$a/readback.json" -Raw|ConvertFrom-Json
 $start=Get-Content "$b/stash98-$Before-$a/BepInEx.log" -Raw;$end=Get-Content "$b/stash98-$After-$a/BepInEx.log" -Raw
 if($old.PID -ne $new.PID -or $old.Candidate -cne $new.Candidate -or $new.NativePills -ne 1 -or !$end.StartsWith($start,[StringComparison]::Ordinal)){throw 'Changed process, inventory or log interval'}
 $delta[$a]=$end.Substring($start.Length);$rows[$a]=@{Early=$start;Late=$end;PID=$new.PID}
}
$initial=[regex]::Matches($rows.Join.Early,'COLLECTIBLE QA state .*?map=1301 grid=(\([^)]+\)) .*?exact=True picked=False')|Select-Object -Last 1
$native=[regex]::Matches($delta.Join,'COLLECTIBLE QA state .*?map=1301 grid=(\([^)]+\)) .*?exact=True picked=False')|Select-Object -Last 1
$walks=[regex]::Matches($delta.Host,'CHARACTER POSE gen=(\d+) map=1301 pose=walk .*?clip=(\w+_walk) grid=(\([^)]+\)) localGrid=(\([^)]+\))')
if(!$initial -or !$native -or !$walks.Count -or $initial.Groups[1].Value -ceq $native.Groups[1].Value){throw 'No native movement/remote walk in this interval'}
$stop=$native.Groups[1].Value
foreach($walk in $walks){
 $gen=$walk.Groups[1].Value;$local=$walk.Groups[4].Value
 $idle=[regex]::Match($delta.Host.Substring($walk.Index),"CHARACTER POSE gen=$gen map=1301 pose=idle .*?clip=(\w+_stand\d+) grid="+[regex]::Escape($stop)+' localGrid='+[regex]::Escape($local))
 if($idle.Success -and $local -ceq '(2, 3, 0)' -and $rows.Host.Late -match 'building=11 .*exact=True picked=True pills=1'){
   return [pscustomobject]@{Before=$Before;After=$After;JoinPID=$rows.Join.PID;HostPID=$rows.Host.PID;From=$initial.Groups[1].Value;To=$stop;HostCell=$local;Walk=$walk.Groups[2].Value;Idle=$idle.Groups[1].Value}
 }
}
throw 'Remote did not walk then idle at the observed native destination'
