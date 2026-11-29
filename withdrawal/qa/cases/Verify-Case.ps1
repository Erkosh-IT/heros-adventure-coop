param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidateSet('A','B','C','D','E','Mid','H')][string]$Case,
      [Parameter(Mandatory)][string]$Before,[Parameter(Mandatory)][string]$Final,[string]$Cut,[string]$Retry,[string]$Replay)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d="$r/results"
function Need($ok,[string]$msg){if(!$ok){throw "$Case $msg"}}
function ReadObject([string]$path){$value=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json;$value}
$fund=ReadObject "$d/funded-migration.json"
$id=$fund.Campaign
$pin=(ReadObject "$r/control/recovery-lab.json").Candidate
function Ledger([string]$path,[int]$expected){
    $b=[IO.File]::ReadAllBytes($path)
    $length=@(213,358,390,406)[$expected]
    Need ($b.Length -eq $length -and [guid]::new([byte[]]$b[4..19]).ToString('N') -ceq $id -and $b[20] -eq 4) 'Unfunded or misidentified ledger'
    if(!$expected){
        Need ((Get-FileHash $path).Hash -ceq $fund.Ledger -and [BitConverter]::ToUInt32($b,0) -eq 0x02534857) 'Funded ledger differs'
        return
    }
    Need ([BitConverter]::ToUInt32($b,0) -eq 0x03534857 -and $b[181] -eq $expected) 'Wrong withdrawal phase'
    [guid]::new([byte[]]$b[182..197]).ToString('N')
}
function Journal([string]$path,[string]$phase){
    $b=[IO.File]::ReadAllBytes($path)
    Need ($b.Length -gt 32 -and $b.Length -lt 1025) 'Recipient journal size'
    $parts=[Text.Encoding]::ASCII.GetString($b,32,$b.Length-32).Split('|')
    Need ($parts.Count -eq 8 -and $parts[0] -ceq '1' -and $parts[6] -ceq $phase) 'Wrong recipient journal phase'
    $parts
}
function Observation([string]$tag,[int]$phase,[int]$jp){
    $actors=@{}
    foreach($role in 'Host','Join'){
        $q="$d/qa-$tag-$role"
        $b=ReadObject "$q/build.json"
        Need ($b.CandidateSHA256 -ceq $pin -and $b.Role -ceq $role) "$tag $role wrong build"
        $p=ReadObject "$d/$tag-$role-process-$($b.Attempt).json"
        Need ($p.PID -eq $b.PID -and $p.Account -ceq "Hero$role" -and $p.Profile -ceq "C:\Users\Hero$role") 'Bad role identity'
        $log=Get-Content "$d/$tag-$role-LogOutput.log" -Raw
        $line=[regex]::Matches($log,"COLLECTIBLE QA state [^\r\n]*? pid=$($b.PID) [^\r\n]*?map=1301 [^\r\n]*?item=23204 count=(\d+) [^\r\n]*?building=11 [^\r\n]*?exact=True picked=(True|False) pills=(\d+) ")
        Need ($line.Count -gt 0) "$tag missing real native $role readback"
        $row=$line[$line.Count-1]
        $n=[int]$row.Groups[1].Value
        Need ($n -eq [int]$row.Groups[3].Value -and $row.Groups[2].Value -ceq ($role -ceq 'Host').ToString() -and
            ($role -cne 'Host' -or $n -eq 1) -and ($role -cne 'Join' -or ($jp -lt 0 -and $n -in 0,1) -or $n -eq $jp)) "$tag $role native count or personal flag disagrees"
        $revision=if($phase -eq 0){2}elseif($phase -eq 3){4}else{3}
        $views=[regex]::Matches($log,"STASH VIEW role=$role [^\r\n]*")
        Need ($views.Count -gt 0 -and $views[$views.Count-1].Value -cmatch "campaign=$id session=([a-f0-9]{32}) connected=True revision=$revision rows=$([int]($phase -eq 0)) fault=\s*$") "$tag $role unavailable or conflicting revision"
        $slot=@(ReadObject "$q/slot.json")
        Need ($slot.Count -eq 16 -and @($slot|Where-Object SHA256 -cnotmatch '^[0-9A-F]{64}$').Count -eq 0) "$tag $role incomplete slot"
        $shot="$q/collectible-qa-$tag-$($b.PID).png"
        Need ((Get-Item $shot).Length -gt 1024) "$tag no $role screenshot"
        $mac=ReadObject "$q/transfer-integrity.json"
        Need ($mac.Campaign -ceq $id -and $mac.Role -ceq $role) 'Wrong MAC namespace'
        if($phase -gt 0 -or $role -ceq 'Host'){
            $file=if($role -ceq 'Host'){'deposit-ledger.bin'}else{'recipient.bin'}
            Need ($mac.Valid -and $mac.SHA256 -ceq (Get-FileHash "$q/$file").Hash) "$tag $role unverified receipt"
        }else{Need (!$mac.Exists -and !(Test-Path "$q/recipient.bin")) 'Unexpected recipient before request'}
        $actors[$role]=[pscustomobject]@{PID=$b.PID;Count=$n;Slot=$slot;Shot=$shot;Log=$log;Attempt=$b.Attempt}
    }
    $receipt=Ledger "$d/qa-$tag-Host/deposit-ledger.bin" $phase
    [pscustomobject]@{Host=$actors.Host;Join=$actors.Join;Receipt=$receipt}
}
$start=Observation $Before 0 0
foreach($role in 'Host','Join'){
    Need (!(Compare-Object $start.$role.Slot @(ReadObject "$d/qa-$($fund.SourceTag)-$role/slot.json") -Property File,SHA256)) 'Restored source differs'
}
$hold=$Case -cin 'C','Mid'
$phase=if($hold){1}else{3}
$joinCount=if($Case -ceq 'C'){0}elseif($Case -ceq 'Mid'){-1}else{1}
$end=Observation $Final $phase $joinCount
Need (!(Compare-Object $start.Host.Slot $end.Host.Slot -Property File,SHA256)) 'Host inventory slot unexpectedly written'
$endStage=if($hold){'Added'}else{'Complete'}
$local=Journal "$d/qa-$Final-Join/recipient.bin" $endStage
Need ($end.Receipt -ceq $local[1]) 'Local and Host transaction mismatch'
if($hold){Need ($end.Join.PID -ne $start.Join.PID) 'Held recipient was not restarted'}
else{
    Need ($end.Join.PID -ne $start.Join.PID -and $local[7] -cmatch '^[A-F0-9]{64}$') 'Finalization without fresh saved Join'
    $names=[string[]]$end.Join.Slot.File
    [Array]::Sort($names,[StringComparer]::Ordinal)
    $sorted=($names|ForEach-Object {$name=$_;$entry=$end.Join.Slot|Where-Object File -ceq $name;"$name $($entry.SHA256)"}) -join [char]10
    $sha=[Security.Cryptography.SHA256]::Create()
    try{$hash=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes($sorted))).Replace('-','')}finally{$sha.Dispose()}
    Need ($hash -ceq $local[7]) 'Reloaded native slot digest differs from completed receipt'
}
$stop=$null
if($Case -cne 'H'){
    $folder="$d/withdrawal-case-$Cut-$Case"
    $stop=ReadObject "$folder/stopped.json"
    $w=ReadObject "$folder/witness.json"
    Need ($stop.Candidate -ceq $pin -and $stop.Campaign -ceq $id -and $stop.StoppedPID -eq $w.PID -and
        $w.Pills -eq 1 -and ([guid]$w.Receipt).ToString('N') -ceq $end.Receipt -and $end.($w.Role).PID -ne $w.PID) 'Cut evidence not bound to fresh state'
    $cutPhase=switch($Case){A{0};B{1};C{1};D{1};E{3};Mid{1}}
    $partialId=Ledger "$folder/ledger.bin" $cutPhase
    if($cutPhase){Need ($partialId -ceq $end.Receipt) 'Cut Host receipt changed after reload'}
    $early=switch($Case){A{'Requested'};B{'Requested'};C{'Added'};D{'Saved'};E{'Saved'};Mid{'Added'}}
    $localCut=Journal "$folder/recipient.bin" $early
    Need ($localCut[1] -ceq $end.Receipt) 'Cut Join receipt differs'
    if($Case -ceq 'Mid'){Need (($stop.JoinChanged.Count -or $stop.JoinMissing.Count) -and $stop.JoinUnchangedActive.Count) 'No proven torn Save0'}
    if($Case -cin 'C','D','Mid'){Need ($stop.SurvivorPID -eq $end.Host.PID) 'Host unexpectedly restarted'}
}
if($Retry){
    $later=Observation $Retry $phase $end.Join.Count
    foreach($s in 'Host','Join'){Need (!(Compare-Object $end.$s.Slot $later.$s.Slot -Property File,SHA256)) 'Retry changed native slot'}
    Need ($later.Join.PID -eq $end.Join.PID -and $later.Join.Log.StartsWith($end.Join.Log,[StringComparison]::Ordinal)) 'Cannot isolate repeat input log'
    $increment=$later.Join.Log.Substring($end.Join.Log.Length)
    $dispatched="DEPOSIT INPUT dispatch pid=$($later.Join.PID) nonce=[a-f0-9]{32} campaign=$id"
    $refused="WITHDRAW REFUSED (?:no available subscribed pill|existing=$endStage id=$($end.Receipt))"
    Need ($later.Receipt -ceq $end.Receipt -and $increment -cmatch $dispatched -and $increment -cmatch $refused -and
        $increment -cnotmatch 'WITHDRAW (NATIVE ADD|JOURNAL|BOUNDARY)' -and
        (Get-FileHash "$d/qa-$Final-Join/recipient.bin").Hash -ceq (Get-FileHash "$d/qa-$Retry-Join/recipient.bin").Hash) 'Retry was not refused with original receipt intact'
    Need ((Get-FileHash "$d/qa-$Final-Host/deposit-ledger.bin").Hash -ceq (Get-FileHash "$d/qa-$Retry-Host/deposit-ledger.bin").Hash) 'Retry changed Host ledger'
}
if($Case -ceq 'H'){
    $trace=ReadObject "$d/withdrawal-case-$Replay-H/replay.json"
    Need ($trace.Receipt -ceq $end.Receipt -and $trace.OldSession -cne $trace.NewSession -and $trace.Host -eq $end.Host.PID -and
        $trace.Join -eq $end.Join.PID -and $trace.OldJoin -ne $trace.Join -and $trace.Duplicated -eq 16 -and
        !(Compare-Object @(16,18,19) @($trace.DroppedKinds))) 'No complete live loss/replay witness'
}
[pscustomobject]@{Result='PASS';Case=$Case;Candidate=$pin;Campaign=$id;Receipt=$end.Receipt;Before=$Before;Cut=$Cut;Final=$Final;Retry=$Retry;Replay=$Replay;
    BeforeHostPID=$start.Host.PID;BeforeJoinPID=$start.Join.PID;FinalHostPID=$end.Host.PID;FinalJoinPID=$end.Join.PID;
    NativeHost=$end.Host.Count;NativeJoin=$end.Join.Count;Available=0;Reserved=[int]$hold;Finalized=[int]!$hold;
    RecipientPhase=$endStage;FinalHostScreenshot=$end.Host.Shot;FinalJoinScreenshot=$end.Join.Shot}
