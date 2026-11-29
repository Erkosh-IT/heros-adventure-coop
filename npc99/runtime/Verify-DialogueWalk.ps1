[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Talker,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
    [switch]$RequireAnimation
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$results=Join-Path (Resolve-Path -LiteralPath $Run) 'results'
$mover=if($Talker -ceq 'Host'){'Join'}else{'Host'}
function Read-Sample($tag,$side){
    $dir=Join-Path $results "npc99-$tag-$side"
    $data=Get-Content -LiteralPath "$dir/readback.json" -Raw|ConvertFrom-Json
    if($data.Role -cne $side -or $data.Nonce -cnotmatch '^[a-f0-9]{32}$' -or $data.Candidate -cnotmatch '^[A-F0-9]{64}$' -or
       !($data.PID -gt 0) -or !$data.Campaign -or $data.Native.Grid.Count -ne 3 -or !$data.Native.Map){throw "Invalid role observation at $dir"}
    $png=[Drawing.Image]::FromFile("$dir/screen.png")
    try{
        if($png.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or $png.Width -ne $data.Native.Width -or $png.Height -ne $data.Native.Height){
            throw "Screenshot format or size differs from native screen at $dir"
        }
    }finally{$png.Dispose()}
    $log=[IO.File]::ReadAllText("$dir/BepInEx.log")
    $anchor="NPC99 OBSERVED role=$side frame=$($data.Frame) nonce=$($data.Nonce)"
    if($log.IndexOf($anchor,[StringComparison]::Ordinal) -lt 0){throw "Log does not contain the native observation at $dir"}
    [pscustomobject]@{Data=$data;Native=$data.Native;Anchor=$anchor;Log=$log;Grid=('('+($data.Native.Grid -join ', ')+')')}
}
$old=@{};$new=@{};$interval=@{}
foreach($side in $Talker,$mover){
    $old[$side]=Read-Sample $Before $side;$new[$side]=Read-Sample $After $side
    $first=$old[$side];$last=$new[$side]
    if($first.Data.PID -ne $last.Data.PID -or $first.Data.Frame -ge $last.Data.Frame -or $first.Data.Candidate -cne $last.Data.Candidate -or
       $first.Data.Campaign -cne $last.Data.Campaign -or $first.Native.Map -ne $last.Native.Map){throw "$side changed process, build, map or campaign"}
    $start=$last.Log.IndexOf($first.Anchor,[StringComparison]::Ordinal)
    $end=$last.Log.IndexOf($last.Anchor,[StringComparison]::Ordinal)
    if($start -lt 0 -or $end -le $start){throw "Missing frame-bounded log interval for $side"}
    $interval[$side]=$last.Log.Substring($start,$end-$start)
}
$speaker=$old[$Talker];$still=$new[$Talker];$from=$old[$mover];$to=$new[$mover]
if($speaker.Data.PID -eq $from.Data.PID -or $speaker.Data.Candidate -cne $from.Data.Candidate -or
   $speaker.Data.Campaign -cne $from.Data.Campaign -or $speaker.Native.Map -ne $from.Native.Map){throw 'Need independent same-map peers in one candidate campaign'}
if(!$speaker.Native.Dialogue -or !$still.Native.Dialogue -or $null -eq $speaker.Native.Target.Id -or
   $null -eq $speaker.Native.Target.Template -or $speaker.Native.Target.Id -ne $still.Native.Target.Id -or
   $speaker.Native.Target.Template -ne $still.Native.Target.Template -or $speaker.Native.Closes -ne $still.Native.Closes -or
   $speaker.Grid -cne $still.Grid){throw "$Talker was not stationary in a continuous conversation with the same NPC"}
if(!$from.Native.Control -or !$to.Native.Control -or $from.Native.Dialogue -or $to.Native.Dialogue -or
   $from.Grid -ceq $to.Grid -or $from.Native.OptionsBuilt -ne $to.Native.OptionsBuilt -or $from.Native.Selections -ne $to.Native.Selections){
    throw "$mover lacks an independent native move during the conversation"
}
$log=$interval[$Talker];$map=$speaker.Native.Map
if($log -match 'CHARACTER (CLEANED|DISABLED)|VISUAL (CLEANED|DISABLED)'){throw 'Remote presentation was interrupted during the conversation'}
$local=[regex]::Escape($speaker.Grid);$destination=[regex]::Escape($to.Grid)
if($log -cnotmatch "NETWORK REMOTE map=$map localGrid=$local remoteGrid=$destination remoteWorld="){
    throw "$Talker did not observe the moving peer's native destination"
}
$animation='UNVERIFIED';$walkClip=$null;$idleClip=$null
foreach($walk in [regex]::Matches($log,"CHARACTER POSE gen=(\d+) map=$map pose=walk [^\r\n]*?clip=(\w+_walk) grid=\([^)]+\) localGrid=$local")){
    $generation=$walk.Groups[1].Value
    $idle=[regex]::Match($log.Substring($walk.Index),"CHARACTER POSE gen=$generation map=$map pose=idle [^\r\n]*?clip=(\w+_stand\d+) grid=$destination localGrid=$local")
    if($idle.Success){$animation='PASS';$walkClip=$walk.Groups[2].Value;$idleClip=$idle.Groups[1].Value;break}
}
if($RequireAnimation -and $animation -cne 'PASS'){throw 'Missing same-generation walk and idle clips at the observed destination'}
[pscustomobject]@{
    Talker=$Talker;Mover=$mover;Before=$Before;After=$After;NPC=$speaker.Native.Target.Id;Map=$map;
    TalkerPID=$speaker.Data.PID;MoverPID=$from.Data.PID;TalkerGrid=$speaker.Grid;From=$from.Grid;To=$to.Grid;
    NativeMovement='PASS';RemotePosition='PASS';RemoteAnimation=$animation;Walk=$walkClip;Idle=$idleClip
}
