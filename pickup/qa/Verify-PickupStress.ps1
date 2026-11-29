param([Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Run).Path
$pre=Get-Content -LiteralPath "$dir/pickup-dual-preflight.json" -Raw|ConvertFrom-Json
if($pre.Case -cnotin 'JoinFirst','Simultaneous'){throw 'Expected JoinFirst or Simultaneous evidence'}
$native=& "$PSScriptRoot/Verify-DualPickup.ps1" -Run $dir -Before $Before -After $After
if($native.Result -cne 'PASS' -or $native.Clients.Count -ne 2){throw 'Native readback did not pass'}
$clients=@{};$delta=@{};$afterText=@{}
foreach($row in $native.Clients){
    $role=$row.Role;$clients[$role]=$row
    $old=[IO.File]::ReadAllText("$dir/results/$Before-$role-LogOutput.log")
    $afterText[$role]=[IO.File]::ReadAllText("$dir/results/$After-$role-LogOutput.log")
    if(!$afterText[$role].StartsWith($old,[StringComparison]::Ordinal)){throw "$role log discontinuity between captures"}
    $delta[$role]=$afterText[$role].Substring($old.Length)
}
function One([string]$body,[string]$pattern,[string]$description){
    $found=[regex]::Matches($body,$pattern,[Text.RegularExpressions.RegexOptions]::Multiline)
    if($found.Count -ne 1){throw "Expected one $description, found $($found.Count)"}
    return $found[0]
}
$prod="^\[Info\s+:Hero's Adventure Co-op Diagnostics\] PICKUP "
$qa='^\[Info\s+:Shrine simultaneous claim observer\] SHRINE RACE '
$winner=[int]$clients.Host.Winner
$receipt=[long]$clients.Host.Receipt
$reservation=One $delta.Host ($prod+"RESERVED winner=$winner request=(?<req>[1-9]\d*) receipt=$receipt\b") 'host reservation'
$request=[long]$reservation.Groups['req'].Value
$commit=One $delta.Host ($prod+"COMMITTED winner=$winner receipt=$receipt\b") 'host commit'
if($commit.Index -le $reservation.Index){throw 'Commit preceded reservation'}
foreach($role in 'Host','Join'){
    $actor=if($role -ceq 'Host'){0}else{1}
    if($pre.Case -ceq 'JoinFirst' -and $actor -ne 1){continue}
    $count=$clients[$role].Before
    $click=[regex]::Match($delta[$role],$prod+"CLICK actor=$actor queued=(?:True|False) count=$count picked=False grid=GridPosition \{ Map = 1301,", 'Multiline')
    if(!$click.Success){throw "$role has no genuine pre-collection click in this interval"}
    $mark=One $delta[$role] ('^\[Info\s+:Shrine pickup observer\] SHRINE QA before-mark pid='+$clients[$role].Process+' frame=\d+ map=1301 building=11 item=23204\b') "$role native mark"
    if($click.Index -ge $mark.Index){throw "$role click occurred after marking"}
}
if($pre.Case -ceq 'Simultaneous'){
    $helper="$dir/control/HerosAdventureCoop.QA.ShrineRace.dll"
    if(!$pre.RaceSHA256 -or (Get-FileHash $helper).Hash -cne $pre.RaceSHA256 -or $pre.JoinPort -ne 32181 -or $pre.RelaySHA256){throw 'Missing isolated Host race helper'}
    [void](One $afterText.Host ($qa+'ready maximumHoldMs=14000 winnerSelection=production\r?$') 'race setup')
    if($afterText.Host -match 'SHRINE RACE inconclusive' -or $afterText.Join -match 'SHRINE RACE '){throw 'Ambiguous race setup or timed-out barrier'}
    $both=One $delta.Host ($qa+'both-queued elapsedMs=(?<ms>\d+) scope=(?<scope>\d+) host=\(actor=0 id=(?<hostId>[1-9]\d*) arrival=(?<hostArrival>[1-9]\d*) eligible=True\) guest=\(actor=1 id=(?<guestId>[1-9]\d*) arrival=(?<guestArrival>[1-9]\d*) eligible=True\) releasing=true\r?$') 'both genuine eligible requests in one locked host observation'
    $ha=[long]$both.Groups['hostArrival'].Value;$ga=[long]$both.Groups['guestArrival'].Value
    $expected=if($ha -lt $ga){0}else{1}
    $winningId=if($expected -eq 0){$both.Groups['hostId'].Value}else{$both.Groups['guestId'].Value}
    if($ha -eq $ga -or $winner -ne $expected -or $request -ne [long]$winningId -or
        $both.Index -ge $reservation.Index -or [long]$both.Groups['ms'].Value -ge 14000){throw 'Production outcome or deadline disagrees with the observed arrivals'}
    $details=[ordered]@{HostArrival=$ha;JoinArrival=$ga;Scope=$both.Groups['scope'].Value;HeldMs=$both.Groups['ms'].Value}
}else{
    $relay="$dir/control/Relay-PickupLoss.ps1"
    if(!$pre.RelaySHA256 -or (Get-FileHash $relay).Hash -cne $pre.RelaySHA256 -or $pre.JoinPort -ne 32182 -or $pre.RaceSHA256){throw 'Missing isolated JoinFirst loss helper'}
    $json="$dir/results/pickup-loss.jsonl"
    $relayHash=$pre.RelaySHA256
    $handoff="$dir/results/pickup-relay-handoff.json"
    if(Test-Path -LiteralPath $handoff){
        $h=Get-Content -LiteralPath $handoff -Raw|ConvertFrom-Json
        $u=Get-Content -LiteralPath "$dir/control/pickup-relay-handoff.json" -Raw|ConvertFrom-Json
        if($u.Next -cne (Get-FileHash "$dir/control/Relay-PickupLoss-Next.ps1").Hash -or
            $u.Handoff -cne (Get-FileHash "$dir/control/Restart-UnclaimedRelay.ps1").Hash -or $h.Handoff -cne $u.Handoff -or
            $h.Plugin -cne $native.PluginSHA256 -or $u.Plugin -cne $h.Plugin -or $u.Previous -cne $relayHash -or $h.Previous -cne $relayHash -or
            $u.Next -cne $h.Next -or $h.Next -ceq $relayHash -or $h.BeforeLogSHA256 -cne (Get-FileHash $json).Hash -or
            $h.AllStagesUntouched -ne $true -or $h.PreviousPID -le 0 -or $h.NextPID -le 0 -or $h.PreviousPID -eq $h.NextPID){throw 'Invalid pre-claim relay handoff'}
        $old=@(Get-Content $json|ForEach-Object {$_|ConvertFrom-Json})
        if($old[0].Event -cne 'ready' -or $old[0].SHA256 -cne $relayHash -or $old[-1].Event -cne 'stopped' -or
            @($old|Where-Object {$_.Event -cnotin 'ready','host-bound','join-bound','stopped'}).Count){throw 'Superseded relay has unexpected events'}
        foreach($stage in 'claim','reservation','winner-receipt','commit'){
            if($null -eq $old[-1].Matching.$stage -or $old[-1].Matching.$stage -ne 0){throw 'Superseded relay saw a pickup'}
        }
        $relayHash=$u.Next
        $json="$dir/results/pickup-loss-after-handoff.jsonl"
    }elseif(Test-Path -LiteralPath "$dir/results/pickup-loss-after-handoff.jsonl"){throw 'Missing relay handoff receipt'}
    $packets=@(foreach($line in [IO.File]::ReadLines($json)){
        try{$entry=$line|ConvertFrom-Json -ErrorAction Stop}catch{throw 'Invalid relay JSONL'}
        if($entry.PSObject.Properties.Name -match '^(Token|Session|Client|BytesBase64|Payload|Packet)$'){throw 'Relay log contains an unredacted field'}
        $entry
    })
    if(!$packets.Count -or $packets[0].Event -cne 'ready' -or $packets[0].Bind -cne '127.0.0.1:32182' -or
        $packets[0].Upstream -cne '127.0.0.1:32181' -or $packets[0].SHA256 -cne $relayHash -or 'relay-error' -cin $packets.Event){throw 'Relay readiness or identity mismatch'}
    $stages='claim','reservation','winner-receipt','commit'
    $set=@{};$session=$null;$processed=0;$sequences=@(0L,0L)
    $port=0;$hostBound=0;$joinBound=0
    foreach($e in $packets){
        if($e.Event -ceq 'host-bound'){$hostBound=$e.PID;continue}
        if($e.Event -ceq 'join-bound'){$joinBound=$e.PID;$port=[int]$e.Port;continue}
        if($e.Event -cnotin 'drop','forward-retry'){continue}
        $stage=$stages[[math]::Floor($processed/2)]
        $expectedEvent=if($processed%2){'forward-retry'}else{'drop'}
        if($processed -ge 8 -or $e.Stage -cne $stage -or $e.Event -cne $expectedEvent){throw 'Missing, extra, or reordered loss/retry event'}
        foreach($field in 'Sequence','Actor','SourcePort','DestinationPort','HostPID','JoinPID','Winner','Phase','Request','Receipt','Applied','AppliedKind','Ack','Bytes'){
            if($null -eq $e.$field -or ($e.$field -isnot [long] -and $e.$field -isnot [int])){throw "Missing numeric relay field $field"}
        }
        $sender=if($stage -cin 'claim','winner-receipt'){1}else{0}
        $source=if($sender){$port}else{32181}
        $dest=if($sender){32181}else{$port}
        if($port -lt 1 -or $port -gt 65535 -or $port -in 32181,32182 -or $e.SourcePort -ne $source -or $e.DestinationPort -ne $dest -or
            $e.HostPID -ne $clients.Host.Process -or $e.JoinPID -ne $clients.Join.Process -or
            $hostBound -ne $e.HostPID -or $joinBound -ne $e.JoinPID -or $e.Actor -ne $sender -or
            $e.Sequence -le $sequences[$sender] -or $e.Bytes -lt 1 -or $e.Bytes -gt 512 -or $e.PacketSHA256 -cnotmatch '^[0-9A-F]{64}$' -or
            $set.ContainsKey($e.PacketSHA256) -or $e.SessionSHA256 -cnotmatch '^[0-9A-F]{64}$' -or
            ($session -and $session -cne $e.SessionSHA256)){throw "Relay provenance, session, direction or sequence mismatch at $stage"}
        $set[$e.PacketSHA256]=$true;$session=$e.SessionSHA256;$sequences[$sender]=$e.Sequence
        if($stage -ceq 'claim'){
            if($e.Phase -ne 0 -or $e.Winner -ne -1 -or $e.Request -ne $request -or $e.Receipt -ne 0 -or $e.Applied -ne 0 -or $e.Ack -ne 0){throw 'Claim does not match the later native reservation'}
        }else{
            $phase=if($stage -ceq 'commit'){2}else{1}
            if($e.Phase -ne $phase -or $e.Winner -ne $winner -or $e.Receipt -ne $receipt){throw "Wrong winner, phase or receipt at $stage"}
            if($sender -eq 0 -and ($e.Request -ne $request -or $e.Ack -ne 1)){throw 'Host did not acknowledge this winning request'}
            if($stage -ceq 'winner-receipt' -and ($e.Applied -ne $receipt -or $e.AppliedKind -ne 1 -or $e.Ack -ne 0)){throw 'Missing recipient proof'}
        }
        $processed++
    }
    if($processed -ne 8){throw "Only $processed of 8 required drop/retry witnesses"}
    $details=[ordered]@{Pairs=4;Stages=$stages;SessionSHA256=$session;LogSHA256=(Get-FileHash $json).Hash}
}
[pscustomobject]@{Result='PASS';Case=$pre.Case;Before=$Before;After=$After;Winner=$winner;Request=$request;
    Receipt=$receipt;PluginSHA256=$native.PluginSHA256;Native=$native.Clients;Stress=$details}
