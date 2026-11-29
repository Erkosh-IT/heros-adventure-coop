param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$base="$r/results"
function Json($dir,$name){$value=Get-Content "$dir/$name.json" -Raw|ConvertFrom-Json;$value}
function Must($x,$why){if(!$x){throw $why}}
function Rows($tag,$role){
 $dir="$base/stash98-$tag-$role";$v=Json $dir readback
 Must ($v.Candidate -ceq $CandidateHash -and $v.Role -ceq $role -and $v.Map -eq 1301) 'Foreign evidence'
 $slot=@(Json $dir slot);Must ($slot.Count -eq 16 -and ($slot|Where-Object {$_.Bytes -lt 16 -or $_.SHA256 -cnotmatch '^[A-F0-9]{64}$'}).Count -eq 0) 'Bad slot members'
 $lines=[string[]]@($slot|ForEach-Object {$_.File+' '+$_.SHA256});[Array]::Sort($lines,[StringComparer]::Ordinal)
 $sha=[Security.Cryptography.SHA256]::Create();try{$digest=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes(($lines -join [char]10)))).Replace('-','')}finally{$sha.Dispose()}
 $png=[IO.File]::ReadAllBytes("$dir/panel.png");Must ($png.Length -gt 1024 -and $png[0] -eq 137 -and $png[1] -eq 80) 'Missing native screenshot'
 @{V=$v;Digest=$digest;Dir=$dir;Log=(Get-Content "$dir/BepInEx.log" -Raw)}
}
function Pair($tag,$h,$j,$s,$rev){
 $z=@{}
 foreach($role in 'Host','Join'){
    $row=Rows $tag $role;$v=$row.V;$p=$v.Panel;$want=if($role -ceq 'Host'){$h}else{$j}
    Must ($v.NativePills -eq $want -and $p.Local -eq $want -and $p.Available -eq $s -and $p.Reserved -eq 0 -and
        $p.Open -and $p.Ready -and $p.Selected -and $p.Quantity -eq 1 -and !$p.Pending -and $p.Revision -eq $rev) "Wrong $role counts/view at $tag"
    $z[$role]=$row
 }
 Must ($z.Host.V.PID -ne $z.Join.V.PID -and $z.Host.V.Campaign -ceq $z.Join.V.Campaign) 'Need paired independent games';$z
}
$idx=Json $base sequence98-index
Must ($idx.Candidate -ceq $CandidateHash -and $idx.Result -eq 'CAPTURED' -and $idx.Transfers.Count -eq 4) 'Sequence incomplete'
$prev=Pair $idx.Initial 2 0 0 1
$seed=Json $r funding-seed
Must ($seed.Manifest -ceq (Get-FileHash "$r/control/test-slots/manifest.json").Hash -and $seed.HostPills -eq 2 -and $seed.JoinPills -eq 0) 'Original qualified checkpoint changed'
$pristine=Json "$r/control/test-slots" manifest
foreach($side in 'Host','Join'){
 $raw=Json $prev[$side].Dir slot
 $members=@($pristine.Members|Where-Object Role -ceq $side)
 $empty=Json $prev[$side].Dir book
 Must ($members.Count -eq 16 -and !(Compare-Object $members $raw -Property File,Bytes,SHA256) -and !$empty.Local -and $empty.History.Count -eq 0) "Starting $side slot or stash was previously used"
}
$seen=@();$report=@()
foreach($n in 0..3){
 $t=$idx.Transfers[$n];$a=$t.Role;$op=$t.Action;$id=$t.Id
 $case=@(@('Host','deposit',1,0,1),@('Join','withdraw',1,1,0),@('Join','deposit',1,0,1),@('Host','withdraw',2,0,0))[$n]
 Must ($a -ceq $case[0] -and $op -ceq $case[1] -and $id -cnotin $seen -and $id -cmatch '^[a-f0-9]{32}$') 'Wrong transfer identity'
 $other=if($a -ceq 'Host'){'Join'}else{'Host'};$act=Rows $t.Apply $a;$w=Rows $t.Writer $a;$f=Rows $t.Fresh $a
 $pair=Pair $t.Final $case[2] $case[3] $case[4] (3+2*$n)
 $count=$pair[$a].V.NativePills;$slot=$w.Digest
 Must ($act.V.Action -ceq $op -and $act.V.PID -eq $prev[$a].V.PID -and $w.V.PID -ne $f.V.PID -and $f.V.PID -eq $pair[$a].V.PID) 'Action process evidence missing'
 Must ($w.Log -match "STASH98 SAVED receipt=$id slot=$slot pills=$count" -and $prev[$a].Digest -cne $slot -and $f.Digest -ceq $slot -and $pair[$a].Digest -ceq $slot -and $pair[$other].Digest -ceq $prev[$other].Digest) 'Uncertified save or unintended peer save change'
 Must ($pair[$a].Log -match "STASH98 LOADED process=([0-9a-f]{32}) slot=$slot pills=$count bag=([A-F0-9]{64})") 'Missing fresh native bag readback'
 $reader=$Matches[1];$bag=$Matches[2]
 $hostDir=$pair.Host.Dir;$mac=Json $hostDir book-check
 Must ($mac.Authenticated -and $mac.SHA256 -ceq (Get-FileHash "$hostDir/book.bin").Hash) 'Ledger authentication missing'
 $bytes=[IO.File]::ReadAllBytes("$hostDir/book.bin")
 Must ($bytes.Length -gt 32 -and [Text.Encoding]::UTF8.GetString($bytes,32,$bytes.Length-32) -ceq [IO.File]::ReadAllText("$hostDir/book.json")) 'Ledger projection differs from signed bytes'
 $book=Json $hostDir book;Must ($book.History.Count -eq $n+1) 'Unexpected ledger length'
 $entry=$book.History[$n];$req=$entry.Request
 Must (([guid]$req.Id).ToString('N') -ceq $id -and [bool]$req.Host -eq ($a -ceq 'Host') -and [bool]$req.Deposit -eq ($op -ceq 'deposit') -and $req.Quantity -eq 1 -and $req.AtRevision -eq 1+2*$n -and $req.Intent.Count -eq $prev[$a].V.NativePills -and $req.Intent.Slot -ceq $prev[$a].Digest -and $req.Intent.After -ceq $bag -and $entry.Save.Bag -ceq $bag -and $entry.Save.Slot -ceq $slot -and ([guid]$entry.VerifiedBy).ToString('N') -ceq $reader -and $entry.VerifiedBy -ne $req.Intent.Writer) 'Ledger proof differs from native data'
 Must ($pair.Host.Log -match "STASH98 FINAL id=$id ") 'Missing host finalization'
 $report+=@(@{Id=$id;Role=$a;Operation=$op;Revision=3+2*$n;NativeCount=$count;Slot=$slot;Host=$case[2];Join=$case[3];Stash=$case[4]})
 $prev=$pair;$seen+=$id
}
$final=Pair $idx.Reload 2 0 0 9
foreach($side in 'Host','Join'){Must ($final[$side].V.PID -ne $prev[$side].V.PID -and $final[$side].Digest -ceq $prev[$side].Digest) 'Final reload differs'}
@{Status='PASS';Candidate=$CandidateHash;Transfers=$report;FinalReload=$idx.Reload}|ConvertTo-Json -Depth 5|Set-Content "$base/sequence98-verdict.json" -Encoding UTF8
"PASS four native transfers and full fresh-process reload $base"
