param([Parameter(Mandatory)][string]$Run,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$ExpectedSHA256)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
$d=Join-Path $r results
$legacy='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
function Require($test,[string]$why){if(!$test){throw $why}}
function Json($path){Get-Content -LiteralPath $path -Raw|ConvertFrom-Json}
function Hex([byte[]]$bytes){[BitConverter]::ToString($bytes).Replace('-','')}
function Digest([byte[]]$bytes){
    $hasher=[Security.Cryptography.SHA256]::Create()
    try{Hex $hasher.ComputeHash($bytes)}finally{$hasher.Dispose()}
}
$camp=[guid](Get-Content "$r/control/campaign.txt" -Raw).Trim()
$cid=$camp.ToString('N')
$release='withdrawal-0.9.6-'+$ExpectedSHA256.Substring(0,8).ToLowerInvariant()
$candidate=Join-Path (Split-Path $r) "$release/HerosAdventureCoop.Diagnostics.dll"
Require ((Get-FileHash -LiteralPath $candidate).Hash -ceq $ExpectedSHA256) 'Archived 0.9.6 bytes differ'
$fund=Json "$d/deposit-native-readback.json"
$upgrade=Json "$d/funded-migration.json"
$stages=Json "$d/withdrawal-stages.json"
Require ($fund.Candidate -ceq $legacy -and ([guid]$fund.Campaign) -eq $camp -and
    $upgrade.Candidate095 -ceq $legacy -and
    $upgrade.Campaign -ceq $cid -and $upgrade.SourceTag -ceq $fund.HostRestart) 'Funded migration identity differs'
if($upgrade.Candidate096 -cne $ExpectedSHA256){
    $from=$upgrade.Candidate096
    $priorTag=[int]$upgrade.Tag
    foreach($file in 'withdrawal-repin.json','withdrawal-repin-final.json'){
        $repin=Json "$d/$file"
        Require ($repin.From -ceq $from -and $repin.To -cmatch '^[0-9A-F]{64}$' -and $repin.From -cne $repin.To -and
            $repin.Campaign -ceq $cid -and $repin.Ledger -ceq $upgrade.Ledger -and $repin.VerifiedRoleBinaries -eq 2 -and
            $repin.VerifiedNativeMembers -eq 32 -and [int]$repin.Tag -gt $priorTag -and [int]$stages.Before -ge [int]$repin.Tag) "Unproven funded-checkpoint repin at $file"
        $from=$repin.To
        $priorTag=[int]$repin.Tag
        if($from -ceq $ExpectedSHA256){break}
    }
    Require ($from -ceq $ExpectedSHA256) 'Repin chain did not reach final verified candidate'
}
$names= ('Achievement Auction BountyHunter DynamicData Faction Game GameCharacter GameTime MapManager News Pagoda PlayerTeam RandomBattle SchedulData Story TouristData' -split ' ') | ForEach-Object {"SaveObject$_.save"}
function Slot($directory){
    $rows=Json "$directory/slot.json"
    Require ($rows.Count -eq 16) "Incomplete manual slot at $directory"
    $members=@{}
    $lines=foreach($f in $names){
        $entry=@($rows|Where-Object File -ceq $f)
        Require ($entry.Count -eq 1 -and $entry[0].Bytes -ge 16 -and $entry[0].Bytes -le 8MB -and $entry[0].SHA256 -cmatch '^[A-F0-9]{64}$') "Bad native file $f at $directory"
        $members[$f]=$entry[0].SHA256
        "$f $($entry[0].SHA256)"
    }
    [pscustomobject]@{Digest=Digest ([Text.Encoding]::ASCII.GetBytes(($lines -join [char]10)));Members=$members}
}
function CheckMacCapture($directory,$role,$filename){
    $path="$directory/transfer-integrity.json"
    if(!(Test-Path -LiteralPath $path -PathType Leaf)){return $false}
    $i=Json $path
    $exists=Test-Path -LiteralPath "$directory/$filename" -PathType Leaf
    Require ($i.Role -ceq $role -and $i.Campaign -ceq $cid -and $i.File -ceq $filename -and $i.Exists -eq $exists) "Incorrect MAC capture at $directory"
    if($exists){Require ($i.Valid -and $i.SHA256 -ceq (Get-FileHash -LiteralPath "$directory/$filename").Hash) "MAC capture mismatch at $directory"}
    $true
}
function Ledger($directory,$phase){
    $file="$directory/deposit-ledger.bin"
    $bytes=[IO.File]::ReadAllBytes($file)
    $storage=Json "$directory/stash-storage.json"
    $metadata=@($storage.Files|Where-Object File -ceq 'ledger.bin')
    $len=@{0=213;1=358;2=390;3=406}[[int]$phase]
    $hash=Digest $bytes
    Require ($storage.Campaign -ceq $cid -and $storage.HasLedger -and $metadata.Count -eq 1 -and $metadata[0].SHA256 -ceq $hash -and $metadata[0].Bytes -eq $len -and $len -eq $bytes.Length) "Wrong ledger export $directory"
    $magic=if($phase -eq 0){0x02534857}else{0x03534857}
    Require ([BitConverter]::ToUInt32($bytes,0) -eq $magic -and [guid]::new([byte[]]$bytes[4..19]) -eq $camp -and $bytes[20] -eq 4) "Wrong ledger version, campaign or uncommitted funding at $directory"
    $data=[ordered]@{SHA256=$hash;Funding=Hex ([byte[]]$bytes[20..180]);DepositId=[guid]::new([byte[]]$bytes[21..36]).ToString('N');HostSlot=Hex ([byte[]]$bytes[149..180]);MacCapture=CheckMacCapture $directory Host 'deposit-ledger.bin'}
    if($phase){
        Require ($bytes[181] -eq $phase) "Withdrawal phase differs at $directory"
        $data.Id=[guid]::new([byte[]]$bytes[182..197]).ToString('N')
        $data.Recipient=[guid]::new([byte[]]$bytes[198..213]).ToString('N')
        $data.Origin=[guid]::new([byte[]]$bytes[214..229]).ToString('N')
        $data.BeforeSlot=Hex ([byte[]]$bytes[230..261])
        $data.BeforeBag=Hex ([byte[]]$bytes[262..293])
        $data.AfterBag=Hex ([byte[]]$bytes[294..325])
        if($phase -ge 2){$data.SavedSlot=Hex ([byte[]]$bytes[326..357])}
        if($phase -eq 3){$data.Fresh=[guid]::new([byte[]]$bytes[358..373]).ToString('N')}
    }
    [pscustomobject]$data
}
function Recipient($directory,$stage){
    $file="$directory/recipient.bin"
    $mac=CheckMacCapture $directory Join 'recipient.bin'
    if(!$stage){
        Require (!(Test-Path -LiteralPath $file)) "Unexpected recipient at $directory"
        return
    }
    $b=[IO.File]::ReadAllBytes($file)
    Require ($b.Length -gt 32 -and $b.Length -lt 1025) "Recipient size differs at $directory"
    $p=[Text.Encoding]::ASCII.GetString($b,32,$b.Length-32).Split('|')
    Require ($p.Count -eq 8 -and $p[0] -ceq '1' -and $p[1] -cmatch '^[0-9a-f]{32}$' -and $p[2] -cmatch '^[0-9a-f]{32}$' -and $p[6] -ceq $stage) "Recipient stage differs at $directory"
    foreach($i in 3,4,5,7){Require ($p[$i] -cmatch '^[0-9A-F]{64}$') "Malformed recipient digest $directory"}
    [pscustomobject]@{Id=$p[1];Origin=$p[2];BeforeSlot=$p[3];BeforeBag=$p[4];AfterBag=$p[5];SavedSlot=$p[7];Phase=$p[6];SHA256=Digest $b;MacCapture=$mac}
}
function Role($tag,$side,$phase,$pillCount,$version,$pin){
    $directory="$d/qa-$tag-$side"
    $b=Json "$directory/build.json"
    $p=Json "$d/$tag-$side-process-$($b.Attempt).json"
    Require ($b.PID -eq $p.PID -and $b.Role -ceq $side -and $b.CandidateSHA256 -ceq $pin -and $b.StartedUtc -ceq $p.StartedUtc -and
        $p.Account -ceq "Hero$side" -and $p.Profile -ceq "C:\Users\Hero$side" -and $b.Tag -ceq $tag) "Role identity differs at $directory"
    $log=[IO.File]::ReadAllText("$d/$tag-$side-LogOutput.log")
    Require ($log.Contains("Loading [Hero's Adventure Co-op Diagnostics $version]")) "Missing BepInEx load at $directory"
    $state=[regex]::Matches($log,("COLLECTIBLE QA state [^\r\n]*? pid="+$p.PID+" [^\r\n]*?map=1301 [^\r\n]*?item=23204 count=(\d+) [^\r\n]*?building=11 [^\r\n]*?exact=True picked=(True|False) pills=(\d+) centipedes=(\d+) "))
    Require ($state.Count -gt 0) "Missing native observer at $directory"
    $g=$state[$state.Count-1].Groups
    Require ([int]$g[1].Value -eq $pillCount -and [int]$g[3].Value -eq $pillCount -and $g[2].Value -ceq ($side -ceq 'Host').ToString()) "Native inventory or collected flag differs at $directory"
    $rev=switch($phase){0{2};1{3};2{3};3{4}}
    $rows=[int]($phase -eq 0)
    $views=[regex]::Matches($log,"STASH VIEW role=$side [^\r\n]*")
    Require ($views.Count -gt 0 -and $views[$views.Count-1].Value -cmatch "^STASH VIEW role=$side campaign=$cid session=([a-f0-9]{32}) connected=True revision=$rev rows=$rows fault=\s*$") "No matching live stash view $directory"
    $session=$Matches[1]
    Require ($session -cne ('0'*32)) 'Invalid session'
    $labels=[regex]::Matches($log,"STASH DISPLAY role=$side text=[^\r\n]*")
    $contents=if($phase -eq 0){'Revival Pill\s+\u00d7\s+1'}elseif($rev -eq 3){'(?:Empty|Reserved|reserved)'}else{'Empty'}
    Require ($labels.Count -gt 0 -and $labels[$labels.Count-1].Value -cmatch "$contents[^\r\n]*rev $rev\s*$") "No matching HUD $directory"
    $shot="$directory/collectible-qa-$tag-$($p.PID).png"
    $png=[IO.File]::ReadAllBytes($shot)
    Require ($png.Length -gt 1024 -and (Hex ([byte[]]$png[0..7])) -ceq '89504E470D0A1A0A') "Game screenshot missing $directory"
    $s=Slot $directory
    # Player.ps1 records its post-launch observation time, not the OS creation ticks.
    # Correlate the plugin's incarnation ID with the observer PID and independent launcher attempt.
    $proc=$null
    if($version -ceq '0.9.6'){
        $ready=[regex]::Matches($log,"DEPOSIT READY process=([a-f0-9]{32}) phase=\w+ role=$side")
        Require ($ready.Count -eq 1) "No unique process identity in $directory"
        $proc=$ready[0].Groups[1].Value
    }
    $ledger=$null;$recipient=$null
    if($side -ceq 'Host'){$ledger=Ledger $directory $phase}else{
        $storage=Json "$directory/stash-storage.json"
        Require ($storage.Role -ceq 'Join' -and $storage.Campaign -ceq $cid -and !$storage.HasLedger -and !(Test-Path "$directory/deposit-ledger.bin")) "Join has Host storage at $directory"
        $recipientStage=if($phase -eq 3){'Complete'}elseif($phase -eq 2){'Saved'}else{$null}
        $recipient=Recipient $directory $recipientStage
    }
    if($version -ceq '0.9.6'){
        $proofFile=if($side -ceq 'Host'){'deposit-ledger.bin'}else{'recipient.bin'}
        Require (CheckMacCapture $directory $side $proofFile) "No guest MAC verification at $directory"
    }
    [pscustomobject]@{PID=$p.PID;Start=$p.StartedUtc;Process=$proc;Slot=$s;Pills=$pillCount;Other=$g[4].Value;Session=$session;Screenshot=$shot;Ledger=$ledger;Journal=$recipient;Log=$log}
}
function Single($log,$pattern,$purpose){
    $found=[regex]::Matches($log,$pattern)
    Require ($found.Count -eq 1) "Expected one $purpose, saw $($found.Count)"
    $found[0].Index
}
$previous=[int]$fund.HostRestart
$records=@{}
foreach($name in 'Legacy','Before','Saved','PendingRestart','Final','Repeated','Reload'){
    if($name -ceq 'Legacy'){
        $tag=$fund.HostRestart;$phase=0;$version='0.9.5';$pin=$legacy
    }else{
        $tag=$stages.$name
        Require ($tag -cmatch '^\d{3}$' -and [int]$tag -gt $previous) "Invalid $name stage"
        $previous=[int]$tag
        $phase=if($name -ceq 'Before'){0}elseif($name -in 'Saved','PendingRestart'){2}else{3}
        $version='0.9.6';$pin=$ExpectedSHA256
    }
    Require ((Get-Content "$d/$tag.status" -Raw).Trim() -ceq 'OK') "Stage $name has no successful export"
    $h=Role $tag Host $phase 1 $version $pin
    $j=Role $tag Join $phase ([int]($phase -gt 0)) $version $pin
    Require ($h.PID -ne $j.PID -and $h.Session -ceq $j.Session) "Unpaired game processes at $name"
    $records[$name]=[pscustomobject]@{Host=$h;Join=$j;Tag=$tag}
}
$l=$records.Legacy;$b=$records.Before;$s=$records.Saved;$p=$records.PendingRestart;$f=$records.Final;$t=$records.Repeated;$z=$records.Reload
Require ($l.Host.Ledger.SHA256 -ceq $upgrade.Ledger -and $b.Host.Ledger.SHA256 -ceq $upgrade.Ledger -and $l.Host.Ledger.DepositId -ceq $fund.Transaction) 'Migration did not retain genuine funding receipt'
$tx=$f.Host.Ledger
Require ($tx.Id -cne $fund.Transaction -and $tx.Id -cne ('0'*32) -and $tx.Recipient -cne ('0'*32) -and
    $tx.Origin -ceq $s.Join.Process -and $tx.Fresh -ceq $f.Join.Process -and $tx.Fresh -cne $tx.Origin) 'Withdrawal identity or native process binding differs'
Require ($b.Join.Slot.Digest -ceq $l.Join.Slot.Digest -and $tx.BeforeSlot -ceq $b.Join.Slot.Digest -and $tx.SavedSlot -ceq $s.Join.Slot.Digest -and
    $tx.BeforeBag -cne $tx.AfterBag -and $tx.BeforeSlot -cne $tx.SavedSlot) 'Invalid preimage or new native generation'
Require ($b.Join.Log.Contains("WITHDRAW LOAD process=$($tx.Origin) pills=0 bag=$($tx.BeforeBag) slot=$($tx.BeforeSlot) ")) 'Original Join native preimage lacks a matching readback'
foreach($n in $names|Where-Object {$_ -cne 'SaveObjectRandomBattle.save'}){
    Require ($b.Join.Slot.Members[$n] -cne $s.Join.Slot.Members[$n]) "Incomplete Join manual save $n"
}
foreach($name in $records.Keys){
    $x=$records[$name];$ledger=$x.Host.Ledger
    Require ($ledger.Funding -ceq $l.Host.Ledger.Funding -and $x.Host.Slot.Digest -ceq $tx.HostSlot -and $x.Join.Other -ceq $l.Join.Other -and $x.Host.Other -ceq $l.Host.Other) "Funding, Host save or unrelated item changed at $name"
    if($name -in 'Legacy','Before'){continue}
    foreach($key in 'Id','Origin','BeforeSlot','BeforeBag','AfterBag','SavedSlot'){
        Require ($tx.$key -ceq $ledger.$key -and $tx.$key -ceq $x.Join.Journal.$key) "Host/Join receipt $key mismatch at $name"
    }
    Require ($x.Join.Slot.Digest -ceq $tx.SavedSlot -and $ledger.Recipient -ceq $tx.Recipient) "Persisted Join slot or recipient changed at $name"
}
Require ($b.Join.Process -ceq $s.Join.Process -and $s.Join.Process -ceq $p.Join.Process -and $p.Host.Process -cne $s.Host.Process -and
    $f.Join.Process -cne $p.Join.Process -and $z.Join.Process -cne $f.Join.Process -and $z.Host.Process -cne $f.Host.Process) 'Missing independent pending restart, fresh verifier or final restarts'
foreach($pair in @(@($s.Host,$p.Host),@($p.Join,$f.Join),@($f.Join,$z.Join),@($f.Host,$z.Host))){
    Require ($pair[0].Start -cne $pair[1].Start -and $pair[0].PID -ne $pair[1].PID) 'Missing distinct physical game process at restart'
}
Require ($s.Host.Ledger.SHA256 -ceq $p.Host.Ledger.SHA256 -and $s.Join.Journal.SHA256 -ceq $p.Join.Journal.SHA256 -and
    $f.Host.Ledger.SHA256 -ceq $t.Host.Ledger.SHA256 -and $f.Host.Ledger.SHA256 -ceq $z.Host.Ledger.SHA256 -and
    $f.Join.Journal.SHA256 -ceq $t.Join.Journal.SHA256 -and $f.Join.Journal.SHA256 -ceq $z.Join.Journal.SHA256) 'Pending or terminal receipt changed on retry or restart'
$id=$tx.Id
Require ($s.Join.Log.StartsWith($b.Join.Log,[StringComparison]::Ordinal)) 'No contiguous Join grant interval'
$delta=$s.Join.Log.Substring($b.Join.Log.Length)
$last=-1
foreach($phaseName in 'Requested','Armed','Added','Saved'){
    $ix=Single $delta "WITHDRAW JOURNAL id=$id phase=$phaseName origin=$($tx.Origin) slot=$($tx.BeforeSlot) before=$($tx.BeforeBag) after=$($tx.AfterBag) saved=" "native recipient phase $phaseName"
    Require ($ix -gt $last) 'Invalid native recipient phase ordering'
    $last=$ix
}
[void](Single $s.Host.Log "WITHDRAW RESERVED id=$id actor=$($tx.Recipient) available=0 reserved=1 revision=3" 'Host reservation')
[void](Single $s.Host.Log "WITHDRAW SEALED id=$id slot=$($tx.SavedSlot) reserved=1" 'Host save attestation')
[void](Single $f.Host.Log "WITHDRAW FINALIZED id=$id fresh=$($tx.Fresh) available=0 reserved=0 finalized=1 revision=4" 'terminal Host commit')
[void](Single $f.Join.Log "WITHDRAW JOURNAL id=$id phase=Complete " 'Join final acknowledgment')
foreach($join in $f.Join,$z.Join){
    Require ($join.Log.Contains("WITHDRAW LOAD process=$($join.Process) pills=1 bag=$($tx.AfterBag) slot=$($tx.SavedSlot) ")) 'Missing fresh native inventory readback'
}
Require ($t.Join.Process -ceq $f.Join.Process -and $t.Join.Log.StartsWith($f.Join.Log,[StringComparison]::Ordinal)) 'No continuous interval for duplicate input'
$retryInterval=$t.Join.Log.Substring($f.Join.Log.Length)
[void](Single $retryInterval 'WITHDRAW REFUSED no available subscribed pill' 'unavailable balance refusal after repeated input')
Require (!$retryInterval.Contains('WITHDRAW JOURNAL')) 'Repeat input unexpectedly updated recipient journal'
[pscustomobject]@{
    Result='PASS';Campaign=$cid;Candidate=$ExpectedSHA256;FundingTransaction=$fund.Transaction;WithdrawalTransaction=$id
    HostPills=1;JoinPills=1;Available=0;Reserved=0;Finalized=1;Revision=4;OriginProcess=$tx.Origin;FreshProcess=$tx.Fresh
    HostSlot=$tx.HostSlot;BeforeJoinSlot=$tx.BeforeSlot;AfterJoinSlot=$tx.SavedSlot;HostLedger=$tx.SHA256;JoinReceipt=$z.Join.Journal.SHA256
    BeforeHostScreenshot=$b.Host.Screenshot;BeforeJoinScreenshot=$b.Join.Screenshot
    AfterHostScreenshot=$z.Host.Screenshot;AfterJoinScreenshot=$z.Join.Screenshot
    ScreenshotContent='Operator visual inspection required';ExportMacCaptured=($tx.MacCapture -and $z.Join.Journal.MacCapture)
}
