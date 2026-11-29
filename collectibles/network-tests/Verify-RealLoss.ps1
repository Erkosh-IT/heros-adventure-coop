param([Parameter(Mandatory)][string]$Run,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
      [ValidatePattern('^[a-z0-9-]{1,24}$')][string]$Label)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Run).Path
$dir=Join-Path $root results
$traceFile=if($Label){"$dir/collectible-packets-$Label.jsonl"}else{"$dir/collectible-packets.jsonl"}
# Fingerprint exactly the bytes parsed. The live relay can append heartbeats during verification.
$traceBytes=[IO.File]::ReadAllBytes($traceFile)
$trace=@([Text.Encoding]::UTF8.GetString($traceBytes) -split '\r?\n'|Where-Object {$_}|ForEach-Object {$_|ConvertFrom-Json -ErrorAction Stop})
$sha=[Security.Cryptography.SHA256]::Create()
try{$traceHash=[BitConverter]::ToString($sha.ComputeHash($traceBytes)).Replace('-','')}finally{$sha.Dispose()}
function Require($condition,[string]$errorText){if(!$condition){throw $errorText}}
$ready=$trace[0]
Require ($ready.Event -ceq 'ready' -and $ready.Bind -ceq '127.0.0.1:32182' -and
    $ready.Upstream -ceq '127.0.0.1:32181' -and $ready.Target -cin '1301/11/23204/2','1400/6/27103/1') 'Unexpected relay start'
Require ((Get-FileHash "$root/control/CollectibleRelay.ps1").Hash -ceq $ready.SHA256) 'Test relay fingerprint mismatch'
Require ('relay-error' -cnotin $trace.Event) 'Relay recorded an error'
$candidate=(Get-FileHash "$root/control/candidate/HerosAdventureCoop.Diagnostics.dll").Hash
$observer=(Get-FileHash "$root/control/candidate/HerosAdventureCoop.QA.CollectibleObserver.dll").Hash
$deployed=Get-Content "$dir/candidate-$candidate.json" -Raw|ConvertFrom-Json
Require ($deployed.Count -eq 2) 'Two hash-checked candidate deployments required'
[int]$map,[int]$building,[int]$item,[int]$quantity=$ready.Target -split '/'
$key="$map/$building"
$native=& "$PSScriptRoot/../qa/Verify-NativePair.ps1" -Run $root -Key $key -Before $Before -After $After
Require ($native.Result -ceq 'PASS' -and $native.Item -eq $item -and $native.Quantity -eq $quantity -and $native.Clients.Count -eq 2) 'Missing real native inventory readbacks'
$readbacks=@{}
foreach($role in 'Host','Join'){
    $install=@($deployed|Where-Object Role -ceq $role)
    Require ($install.Count -eq 1 -and $install[0].Next -ceq $candidate -and $install[0].Observer -ceq $observer -and
        $install[0].Plugins.Replace('/','\') -ceq "C:\HeroDual\$role\BepInEx\plugins") "$role deployment pins missing"
    $rows=@($native.Clients|Where-Object Role -ceq $role)
    $initialProcess=Get-Content "$dir/$Before-$role-process-*.json" -Raw|ConvertFrom-Json
    Require ($rows.Count -eq 1 -and $rows[0].PID -gt 0 -and $rows[0].PID -eq $initialProcess.PID -and
        $initialProcess.Account -ceq "Hero$role" -and $rows[0].Winner -eq 1) "$role process or native winner mismatch"
    $readbacks[$role]=$rows[0]
}
$receipt=[long]$readbacks.Host.Receipt
$hostText=[IO.File]::ReadAllText("$dir/$After-Host-LogOutput.log")
$reservation=[regex]::Matches($hostText,"PICKUP RESERVED winner=1 request=([1-9]\d*) receipt=$receipt [^\r\n]*?key=$key\b")
Require ($reservation.Count -eq 1) 'Missing matching native request identifier'
$request=[long]$reservation[0].Groups[1].Value
$inputEvents=@($trace|Where-Object Event -cin 'invalid-input','free-after-invalid')
$cases='unknown-building','wrong-reward','wrong-map'
Require ($inputEvents.Count -eq 6) 'Expected three invalid test inputs, each followed by a Free host observation'
for($i=0;$i -lt 3;$i++){
    $bad=$inputEvents[2*$i];$free=$inputEvents[2*$i+1]
    Require ($bad.Event -ceq 'invalid-input' -and $bad.Case -ceq $cases[$i] -and $free.Event -ceq 'free-after-invalid' -and
        $free.Case -ceq $bad.Case -and $bad.Sequence -gt 0 -and $free.InputSequence -eq $bad.Sequence -and
        $free.Phase -eq 0 -and $free.Receipt -eq 0 -and $bad.JoinPID -eq $readbacks.Join.PID -and
        $bad.HostPID -eq $readbacks.Host.PID -and $free.HostPID -eq $readbacks.Host.PID -and
        $bad.PacketSHA256 -cmatch '^[A-F0-9]{64}$') "Invalid negative control evidence $i"
    switch($cases[$i]){
        'unknown-building'{Require ($bad.Building -eq 2147480000 -and $bad.Map -eq $map -and $bad.Quantity -eq $quantity) 'Building control mismatch'}
        'wrong-map'{Require ($bad.Map -eq 2147480000 -and $bad.Building -eq $building -and $bad.Quantity -eq $quantity) 'Map control mismatch'}
        'wrong-reward'{Require ($bad.Quantity -eq 0 -and $bad.Map -eq $map -and $bad.Building -eq $building) 'Quantity control mismatch'}
    }
}
$packets=@($trace|Where-Object Event -cin 'drop','forward-retry')
Require ($packets.Count -eq 8) 'Expected exactly eight pickup loss/retry witnesses'
$stages='claim','reservation','winner-receipt','commit'
$wire=@()
$hostBound=@($trace|Where-Object {$_.Event -ceq 'host-bound' -and $_.PID -eq $readbacks.Host.PID})
$joinBound=@($trace|Where-Object {$_.Event -ceq 'join-bound' -and $_.PID -eq $readbacks.Join.PID})
Require ($hostBound.Count -eq 1 -and $joinBound.Count -eq 1 -and $hostBound[0].Port -eq 32181) 'Missing unique socket owner observations'
for($i=0;$i -lt 4;$i++){
    $drop=$packets[2*$i];$retry=$packets[2*$i+1]
    $actor=if($i%2){0}else{1}
    foreach($p in $drop,$retry){
        $sourcePort=if($actor){$joinBound[0].Port}else{32181}
        $destinationPort=if($actor){32181}else{$joinBound[0].Port}
        Require ($p.Stage -ceq $stages[$i] -and $p.Actor -eq $actor -and $p.HostPID -eq $readbacks.Host.PID -and
            $p.JoinPID -eq $readbacks.Join.PID -and $p.SourcePort -eq $sourcePort -and $p.DestinationPort -eq $destinationPort -and
            $p.SessionSHA256 -ceq $packets[0].SessionSHA256 -and $p.SessionSHA256 -cmatch '^[A-F0-9]{64}$' -and
            $p.PacketSHA256 -cmatch '^[A-F0-9]{64}$' -and $p.Bytes -gt 0 -and $p.Bytes -le 512) "Wrong packet identity at $($stages[$i])"
        $phase=@(0,1,1,2)[$i];$winningActor=if($i){1}else{-1};$expectedReceipt=if($i){$receipt}else{0}
        Require ($p.Phase -eq $phase -and $p.Winner -eq $winningActor -and $p.Receipt -eq $expectedReceipt) 'Wire state differs from native decision'
        if($i -ne 2){Require ($p.Request -eq $request) 'Different request'}
        if($i -eq 2){Require ($p.Applied -eq $receipt -and $p.AppliedKind -eq 1) 'Winner proof not retried'}
    }
    Require ($drop.Event -ceq 'drop' -and $retry.Event -ceq 'forward-retry' -and $drop.Sequence -gt 0 -and
        $retry.Sequence -gt $drop.Sequence -and $retry.PacketSHA256 -cne $drop.PacketSHA256) 'Missing distinct newer retry'
    $wire+=[ordered]@{Stage=$drop.Stage;Dropped=$drop.Sequence;Retried=$retry.Sequence}
}
$replayed=@($trace|Where-Object Event -ceq 'stale-claim-sent');$still=@($trace|Where-Object Event -ceq 'collected-after-replay')
Require ($replayed.Count -eq 1 -and $still.Count -eq 1 -and $replayed[0].Sequence -eq $packets[0].Sequence -and
    $replayed[0].PacketSHA256 -ceq $packets[0].PacketSHA256 -and $replayed[0].Receipt -eq $receipt -and
    $replayed[0].HostPID -eq $readbacks.Host.PID -and $replayed[0].JoinPID -eq $readbacks.Join.PID -and
    $still[0].HostPID -eq $readbacks.Host.PID -and $still[0].Receipt -eq $receipt -and $still[0].Phase -eq 2 -and
    $still[0].Winner -eq 1 -and $still[0].Sequence -gt $packets[-1].Sequence) 'Missing unchanged host receipt following stale byte replay'
Require ([array]::IndexOf($trace,$inputEvents[-1]) -lt [array]::IndexOf($trace,$packets[0]) -and
    [array]::IndexOf($trace,$packets[-1]) -lt [array]::IndexOf($trace,$replayed[0]) -and
    [array]::IndexOf($trace,$replayed[0]) -lt [array]::IndexOf($trace,$still[0])) 'Trace ordering disagrees with test'
$final=$trace[-1].Event -ceq 'stopped'
if($final){Require ($trace[-1].AllFourRetried -eq $true -and $trace[-1].InvalidUncommitted -eq 3 -and
    $trace[-1].ReplayedAndStillCollected -eq $true) 'Relay final accounting disagrees with witnesses'}
[pscustomobject]@{Result='PASS';Target=$ready.Target;CandidateSHA256=$candidate;Before=$Before;After=$After;Receipt=$receipt.ToString();
    Clients=$readbacks;Retried=$wire;Invalid=$cases;StaleSequence=$replayed[0].Sequence;FinalTrace=$final;TraceBytes=$traceBytes.Length;TraceSHA256=$traceHash}
