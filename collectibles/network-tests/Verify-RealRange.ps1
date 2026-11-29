param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Capture)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Run).Path;$dir="$root/results"
function Require($value,$reason){if(!$value){throw $reason}}
$raw=[IO.File]::ReadAllBytes("$dir/shrine-range.jsonl")
$trace=@([Text.Encoding]::UTF8.GetString($raw) -split '\r?\n'|Where-Object {$_}|ForEach-Object {$_|ConvertFrom-Json})
$ready=$trace[0];$send=@($trace|Where-Object Event -ceq 'out-of-range-sent');$ack=@($trace|Where-Object Event -ceq 'out-of-range-rejected')
Require ($ready.Event -ceq 'ready' -and $ready.Target -ceq '1301/11/23204/2' -and $ready.Reach -eq 2 -and
    $ready.Bind -ceq '127.0.0.1:32183' -and $ready.Host -ceq '127.0.0.1:32181' -and
    $ready.Script -ceq (Get-FileHash "$root/control/ShrineRange.ps1").Hash -and $ready.Candidate -ceq (Get-FileHash "$root/control/candidate/HerosAdventureCoop.Diagnostics.dll").Hash) 'Wrong QA or production build'
Require ($send.Count -eq 1 -and $ack.Count -eq 1 -and 'relay-error' -cnotin $trace.Event) 'Missing the single range probe and explicit rejection'
$s=$send[0];$a=$ack[0];$begin=[datetimeoffset]::Parse($s.Utc);$end=[datetimeoffset]::Parse($a.Utc)
Require ($end -ge $begin -and $s.Map -eq 1301 -and $s.Building -eq 11 -and $s.Item -eq 23204 -and $s.Quantity -eq 2 -and
    $s.Z -eq 0 -and $s.Distance -eq ([math]::Abs([long]$s.X-2)+[math]::Abs([long]$s.Y-2)) -and $s.Distance -gt 2 -and
    $s.HostPID -gt 0 -and $s.JoinPID -gt 0 -and $s.HostPID -ne $s.JoinPID -and $s.JoinPort -gt 0 -and
    $a.HostPID -eq $s.HostPID -and $a.JoinPID -eq $s.JoinPID -and $s.HostEpoch -gt 0 -and $s.JoinEpoch -gt 0 -and
    $a.HostEpoch -eq $s.HostEpoch -and $a.JoinEpoch -eq $s.JoinEpoch -and $s.Sequence -gt 0 -and $a.Sequence -gt 0 -and
    $s.SessionSHA256 -cmatch '^[A-F0-9]{64}$' -and $s.SessionSHA256 -ceq $a.SessionSHA256 -and
    $s.OriginalSHA256 -cmatch '^[A-F0-9]{64}$' -and $s.PacketSHA256 -cmatch '^[A-F0-9]{64}$' -and $s.OriginalSHA256 -cne $s.PacketSHA256 -and
    $a.PacketSHA256 -cmatch '^[A-F0-9]{64}$' -and $s.Request -eq 1 -and $a.Request -eq 1 -and $a.Ack -eq 2 -and $a.Phase -eq 0 -and $a.Winner -eq -1 -and $a.Receipt -eq 0) 'Distance, identity or rejection semantics mismatch'
$clients=foreach($role in 'Host','Join'){
    $id=if($role -ceq 'Host'){$s.HostPID}else{$s.JoinPID}
    $process=Get-Content "$dir/$Capture-$role-process-*.json" -Raw|ConvertFrom-Json
    Require ($process.Account -ceq "Hero$role" -and $process.PID -eq $id -and $process.Profile -ceq "C:\Users\Hero$role") "$role wrong process"
    $log=[IO.File]::ReadAllText("$dir/$Capture-$role-LogOutput.log")
    Require ($log -cmatch 'PICKUP READY actor=[01] map=1301 building=11 item=23204 quantity=2 phase=Free' -and
        $log -cnotmatch "COLLECTIBLE QA (?:before|after)-mark pid=$id frame=\d+ map=1301 building=11\b" -and
        $log -cnotmatch 'PICKUP (?:GRANTED|EMPTY|RESERVED|COMMITTED) [^\r\n]*key=1301/11\b') "$role native state changed or missing"
    $states=@([regex]::Matches($log,"COLLECTIBLE QA state utc=(\S+) pid=$id frame=(\d+) map=1301 grid=\((-?\d+), (-?\d+), 0\) item=23204 count=(\d+) story=False control=(?:True|False) building=11 name=xianglu1_2_2 exact=True picked=False pills=(\d+) centipedes=(\d+)")|ForEach-Object {
        [pscustomobject]@{Utc=[datetimeoffset]::Parse($_.Groups[1].Value);Frame=[int]$_.Groups[2].Value;X=[int]$_.Groups[3].Value;Y=[int]$_.Groups[4].Value;Count=[int]$_.Groups[5].Value;Pills=[int]$_.Groups[6].Value;Centipedes=[int]$_.Groups[7].Value}
    })
    $before=$states|Where-Object {$_.Utc -le $begin}|Select-Object -Last 1
    $after=$states|Where-Object {$_.Utc -ge $end}|Select-Object -Last 1
    Require ($before -and $after -and $before.Frame -lt $after.Frame -and $before.Count -eq $before.Pills -and $after.Count -eq $after.Pills -and
        $before.Pills -eq $after.Pills -and $before.Centipedes -eq $after.Centipedes) "$role lacks matching native inventory and uncollected readbacks around probe"
    if($role -ceq 'Join'){
        $matching=@($states|Where-Object {$_.X -eq $s.X -and $_.Y -eq $s.Y -and [math]::Abs(($_.Utc-$begin).TotalSeconds) -lt 3})
        $firstAfter=$states|Where-Object {$_.Utc -ge $begin}|Select-Object -First 1
        $bracket=$before.X -eq $s.X -and $before.Y -eq $s.Y -and $firstAfter.X -eq $s.X -and $firstAfter.Y -eq $s.Y
        Require ($matching.Count -gt 0 -or $bracket) 'Real Join grid neither sampled near request nor bracketed by matching native samples'
    }
    [pscustomobject]@{Role=$role;PID=$id;Before=$before.Count;After=$after.Count;Uncollected=$true;BeforeFrame=$before.Frame;AfterFrame=$after.Frame}
}
$sha=[Security.Cryptography.SHA256]::Create()
try{$hash=[BitConverter]::ToString($sha.ComputeHash($raw)).Replace('-','')}finally{$sha.Dispose()}
[pscustomobject]@{Result='PASS';Scope='QA request over real native position report';Capture=$Capture;Distance=$s.Distance;Reach=2;Request=$s.Request;Ack=$a.Ack;Receipt=$a.Receipt;Clients=$clients;TraceBytes=$raw.Length;TraceSHA256=$hash}
