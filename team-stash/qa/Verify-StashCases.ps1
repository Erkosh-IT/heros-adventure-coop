param([Parameter(Mandatory)][string]$Run,[ValidateSet('Initial','Reconnect','Replay','All')][string]$Through='All')
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$d="$r/results"
$tags=Get-Content "$d/stash-cases.json" -Raw|ConvertFrom-Json
$spec=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
$campaign=[guid]::ParseExact((Get-Content "$r/control/campaign.txt" -Raw).Trim(),'D').ToString('N')
if($spec.Scope -cne 'TheLastGame GSE 0.9.4 disposable team stash' -or (Get-FileHash "$r/release/HerosAdventureCoop.Diagnostics.dll").Hash -cne $spec.Candidate){throw 'Wrong candidate'}
function Need($condition,$message){if(!$condition){throw $message}}
function ReadRole($tag,$role){
    $base="$d/qa-$tag-$role"
    $b=Get-Content "$base/build.json" -Raw|ConvertFrom-Json
    $p=Get-Content "$d/$tag-$role-process-$($b.Attempt).json" -Raw|ConvertFrom-Json
    $native=[IO.File]::ReadAllText("$d/$tag-$role-LogOutput.log")
    Need ($b.Role -ceq $role -and $b.CandidateSHA256 -ceq $spec.Candidate -and $b.PID -eq $p.PID -and $p.Account -ceq "Hero$role" -and $p.Profile -ceq "C:\Users\Hero$role" -and $native.Contains("Loading [Hero's Adventure Co-op Diagnostics 0.9.4]")) "Wrong game process $tag $role"
    $log=[IO.File]::ReadAllText("$base/stash-log.txt")
    $storage=Get-Content "$base/stash-storage.json" -Raw|ConvertFrom-Json
    Need ($storage.Role -ceq $role -and $storage.Campaign -ceq $campaign) 'Wrong storage namespace'
    if($role -ceq 'Join'){Need (!$storage.HasLedger -and @($storage.Files).Count -eq 0) 'Join acquired an authoritative ledger'}
    $files=Get-Content "$base/slot.json" -Raw|ConvertFrom-Json
    Need ($files.Count -eq 16 -and @($files.File|Select-Object -Unique).Count -eq 16) "Incomplete manual slot $tag $role"
    $pat="STASH VIEW role=$role campaign=$campaign session=([0-9a-f]{32}) connected=(True|False) revision=(unknown|\d+) rows=(unknown|\d+) fault=([^\r\n]*)"
    $views=[regex]::Matches($log,$pat)
    $v=if($views.Count){$x=$views[$views.Count-1].Groups;[pscustomobject]@{Session=$x[1].Value;Connected=$x[2].Value;Revision=$x[3].Value;Rows=$x[4].Value;Fault=$x[5].Value}}
    $reject=[regex]::Matches($log,"STASH REJECT role=$role total=(\d+)")
    $n=if($reject.Count){[long]$reject[$reject.Count-1].Groups[1].Value}else{0}
    $ledger=@($storage.Files|Where-Object File -ceq 'ledger.bin')
    [pscustomobject]@{Role=$role;ID=$b.PID;Attempt=$b.Attempt;Native=$native;Log=$log;View=$v;Ledger=$ledger;Rejected=$n;Files=$files}
}
function Pair($tag){
    $h=ReadRole $tag 'Host';$j=ReadRole $tag 'Join'
    Need ($h.ID -ne $j.ID -and $h.Ledger.Count -eq 1 -and $h.Ledger[0].Bytes -eq 61) "Expected distinct games and a durable empty ledger: $tag"
    foreach($s in $h,$j){
        Need ($s.Log.Contains("STASH READY role=$($s.Role) campaign=$campaign ") -and $s.View.Connected -ceq 'True' -and $s.View.Session -cne ('0'*32) -and $s.View.Revision -ceq '1' -and $s.View.Rows -ceq '0' -and !$s.View.Fault) "Stash not connected/empty: $tag $($s.Role)"
    }
    Need ($h.View.Session -ceq $j.View.Session) "Different sessions at $tag"
    [pscustomobject]@{Host=$h;Join=$j;Session=$h.View.Session;Hash=$h.Ledger[0].SHA256}
}
function SameSlot($a,$b){Need (!(Compare-Object $a.Files $b.Files -Property File,SHA256)) "Unexpected manual slot change for $($a.Role)"}
function Bag($s){
    $m=[regex]::Matches($s.Native,"COLLECTIBLE QA state .* pid=$($s.ID) .*map=1400 .*item=27103 count=1 story=False control=True building=6 name=guanmu2_34_5 exact=True picked=True pills=(\d+) centipedes=1 ")
    Need ($m.Count -gt 0) "No native picked bush / Centipede readback $($s.Role)"
    [int]$m[$m.Count-1].Groups[1].Value
}
$result=[ordered]@{CandidateSHA256=$spec.Candidate;Campaign=$campaign}
$a=Pair $tags.Initial
$result.AtoD=@{Result='PASS';Tag=$tags.Initial;HostPID=$a.Host.ID;JoinPID=$a.Join.ID;Session=$a.Session;Revision=1;Rows=0;HostLedgerSHA256=$a.Hash}
if($Through -ne 'Initial'){
    $away=ReadRole $tags.JoinAway 'Host';$e=Pair $tags.JoinBack;$f=Pair $tags.HostBack
    Need ($away.ID -eq $a.Host.ID -and $away.View.Connected -ceq 'False' -and $a.Host.ID -eq $e.Host.ID -and $a.Join.ID -ne $e.Join.ID -and $e.Session -cne $a.Session -and $e.Hash -ceq $a.Hash) 'Join disconnect/restart failed'
    $sealed=Get-Content "$d/stash-sealed-$($tags.HostBack).json" -Raw|ConvertFrom-Json
    Need ($sealed.Campaign -ceq $campaign -and !$sealed.CreateIfMissing -and $sealed.SHA256 -ceq $a.Hash -and $e.Host.ID -ne $f.Host.ID -and $e.Join.ID -eq $f.Join.ID -and $e.Session -cne $f.Session -and $f.Hash -ceq $a.Hash) 'Host restore or unchanged Join failed'
    foreach($role in 'Host','Join'){SameSlot $a.$role $e.$role;SameSlot $e.$role $f.$role}
    $result.E=@{Result='PASS';Away=$tags.JoinAway;Back=$tags.JoinBack;OldJoinPID=$a.Join.ID;FreshJoinPID=$e.Join.ID;Session=$e.Session}
    $result.F=@{Result='PASS';Restart=$tags.HostBack;OldHostPID=$e.Host.ID;FreshHostPID=$f.Host.ID;Session=$f.Session;LedgerSHA256=$f.Hash}
}
if($Through -in 'Replay','All'){
    $g=Pair $tags.Stale;$pkt=Get-Content "$d/stash-relay-replay-$($tags.Stale).json" -Raw|ConvertFrom-Json
    Need ($pkt.OldSession -cne $pkt.CurrentSession -and $pkt.OldSession -cin $a.Session,$e.Session -and $pkt.CurrentSession -ceq $g.Session -and $g.Session -ceq $f.Session -and $g.Hash -ceq $a.Hash -and $pkt.ReadLength -eq 96 -and $pkt.StateLength -eq 105) 'Stale packet evidence or durable state differs'
    foreach($role in 'Host','Join'){
        Need ($g.$role.ID -eq $f.$role.ID -and $g.$role.Rejected -gt $f.$role.Rejected) "No real stale-packet rejection on $role"
        SameSlot $f.$role $g.$role
    }
    $result.G=@{Result='PASS';Replay=$tags.Stale;OldSession=$pkt.OldSession;CurrentSession=$g.Session;HostRejected=$g.Host.Rejected;JoinRejected=$g.Join.Rejected}
}
if($Through -ceq 'All'){
    $maps=Get-Content "$d/stash-movement-maps.json" -Raw|ConvertFrom-Json
    $mapProof=@($maps|Where-Object {$_ -and $_.Rejoined -and $_.BothPuppetsRecreated})
    Need ($mapProof.Count -eq 1) 'No same-map/reconnect control capture'
    $last=Pair $mapProof[0].Rejoined
    $h=ReadRole $tags.Corrupt 'Host';$j=ReadRole $tags.Corrupt 'Join'
    $bad=Get-Content "$d/stash-corrupted-$($tags.Corrupt).json" -Raw|ConvertFrom-Json
    Need ($bad.Campaign -ceq $campaign -and $bad.Before -ceq $a.Hash -and $bad.After -cne $a.Hash -and $h.Ledger.Count -eq 1 -and $h.Ledger[0].SHA256 -ceq $bad.After -and $h.ID -ne $last.Host.ID -and $j.ID -eq $last.Join.ID) 'Damaged ledger changed or wrong restart'
    Need ($h.Log.Contains("STASH UNAVAILABLE role=Host campaign=$campaign") -and !$h.View -and $j.View.Connected -ceq 'False') 'Damaged store did not fail closed'
    SameSlot $last.Host $h;SameSlot $last.Join $j
    Need ((Bag $h) -eq (Bag $last.Host) -and (Bag $j) -eq (Bag $last.Join)) 'Native forest inventory changed after ledger damage'
    $result.H=@{Result='PASS';Tag=$tags.Corrupt;DamagedSHA256=$bad.After;PreservedMembersPerRole=16;NativeCentipedesPerRole=1}
}
$result|ConvertTo-Json -Depth 4|Set-Content "$d/stash-foundation-$Through.json"
$result|ConvertTo-Json -Depth 4

