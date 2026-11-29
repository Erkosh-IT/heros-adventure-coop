param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$v=Get-Content "$b/release98-verdict.json" -Raw|ConvertFrom-Json
function Need($x,$m){if(!$x){throw $m}}
function ReadProof($t,$a,$name){$value=Get-Content "$b/stash98-$t-$a/$name.json" -Raw|ConvertFrom-Json;$value}
function LogProof($t,$a){Get-Content "$b/stash98-$t-$a/BepInEx.log" -Raw}
Need ($v.Status -cin 'CAPTURED','PASS' -and $v.Candidate -ceq $CandidateHash) 'No complete release capture'
& "$PSScriptRoot/Verify-Sequence.ps1" -Run $r -CandidateHash $CandidateHash
$c=Get-Content "$b/cut98-verdict.json" -Raw|ConvertFrom-Json
Need ($c.Status -ceq 'PASS' -and $c.Candidate -ceq $CandidateHash) 'Missing case C evidence'
$before=ReadProof $c.Before Join readback;$cut=ReadProof $c.Cut Join cut;$pre=ReadProof $c.BeforeReplay Join readback;$paid=ReadProof $c.Replay Join readback
$f=ReadProof $c.Final Join readback;$h=ReadProof $c.Final Host readback
$id=([guid]$cut.Receipt).ToString('N')
Need ($cut.Candidate -ceq $CandidateHash -and $cut.Boundary -ceq 'DurableApplied' -and $cut.ExitCode -ne 0 -and $c.Id -ceq $id -and
  $before.NativePills -eq 0 -and $before.PID -eq $cut.PID -and $cut.NativePills -eq 1 -and $pre.NativePills -eq 0 -and
  $paid.NativePills -eq 1 -and $f.NativePills -eq 1 -and $h.NativePills -eq 1 -and $paid.PID -eq $pre.PID -and
  (@($cut.PID,$pre.PID,$f.PID)|Sort-Object -Unique).Count -eq 3) 'Native cut/three-process replay differs'
$preFiles=ReadProof $c.Before Join slot;$cutFiles=ReadProof $c.Cut Join slot;$loadFiles=ReadProof $c.BeforeReplay Join slot
$saved=ReadProof $c.Replay Join slot;$done=ReadProof $c.Final Join slot
Need ($preFiles.Count -eq 16 -and !(Compare-Object $preFiles $cutFiles -Property File,SHA256) -and !(Compare-Object $preFiles $loadFiles -Property File,SHA256) -and
  (Compare-Object $preFiles $saved -Property File,SHA256) -and !(Compare-Object $saved $done -Property File,SHA256)) 'Preimage or recovered native saved files differ'
$proofBook=ReadProof $c.Final Host book;$last=$proofBook.History[-1];$held=(ReadProof $c.Held Host book).History[-1]
Need (([guid]$last.Request.Id).ToString('N') -ceq $id -and $last.Request.Id -ceq $held.Request.Id -and $last.Request.Intent.Writer -ceq $held.Request.Intent.Writer -and $last.Request.Intent.Slot -ceq $held.Request.Intent.Slot -and $held.Save -eq $null -and [guid]$held.VerifiedBy -eq [guid]::Empty -and $last.Save -and $last.VerifiedBy -ne $last.Request.Intent.Writer -and $last.VerifiedBy -ne $last.Replay -and [guid]$last.Replay -ne [guid]::Empty -and $last.Replay -ne $last.Request.Intent.Writer -and $proofBook.History.Count -eq 6 -and !$last.Request.Deposit -and !$last.Request.Host -and $last.Request.Quantity -eq 1) 'Receipt continuity/fresh certificate failed'
foreach($tag in $c.Held,$c.Final){
 $auth=ReadProof $tag Host book-check;$base="$b/stash98-$tag-Host"
 $bytes=[IO.File]::ReadAllBytes("$base/book.bin")
 Need ($auth.Authenticated -and $auth.SHA256 -ceq (Get-FileHash "$base/book.bin").Hash -and $bytes.Length -gt 32 -and
  [Text.Encoding]::UTF8.GetString($bytes,32,$bytes.Length-32) -ceq [IO.File]::ReadAllText("$base/book.json")) 'Unauthenticated Host ledger or unrelated projection'
}
foreach($read in $h,$f){Need ($read.Candidate -ceq $CandidateHash -and $read.Panel.Ready -and !$read.Panel.Pending -and $read.Panel.Revision -eq 13 -and $read.Panel.Available -eq 0 -and $read.Panel.Reserved -eq 0) 'Incorrect terminal stash'}
$slot=$last.Save.Slot
Need ((LogProof $c.Final Host) -match "STASH98 REPLAY id=$id " -and (LogProof $c.Final Host) -match "STASH98 FINAL id=$id " -and
   (LogProof $c.Replay Join) -match "STASH98 SAVED receipt=$id slot=$slot pills=1" -and (LogProof $c.Final Join) -match "STASH98 LOADED process=\w+ slot=$slot pills=1") 'Runtime recovery evidence missing'
$null=& "$PSScriptRoot/Verify-Walk98.ps1" -Run $r -Before $c.Final -After $v.Movement
$map=Get-Content "$b/maploot98-verdict.json" -Raw|ConvertFrom-Json
Need ($map.Status -ceq 'PASS' -and $map.Candidate -ceq $CandidateHash -and (ReadProof $map.PointerPlus Host readback).Panel.Quantity -eq 2 -and !(ReadProof $map.PointerClose Host readback).Panel.Open) 'Mouse controls did not reach the game'
$apart=LogProof $map.Apart Join;$hostApart=LogProof $map.HostApart Host
$last=[regex]::Matches($hostApart,'CHARACTER (CREATED|CLEANED) gen=\d+ map=1301 object=-?\d+')|Select-Object -Last 1
Need ($apart -match 'NAVIGATOR LOAD stock=GameManager.LoadGame slot=Save0 map=1400' -and $apart -match 'map=1400 .*control=True' -and $apart -notmatch 'CHARACTER CREATED .*map=1400' -and $last.Groups[1].Value -ceq 'CLEANED') 'Wrong map or stale remote'
foreach($side in 'Host','Join'){$last=[regex]::Matches((LogProof $map.Together $side),'CHARACTER (CREATED|CLEANED) gen=\d+ map=1301 object=-?\d+')|Select-Object -Last 1;Need ($last.Groups[1].Value -ceq 'CREATED') 'Same-map puppet did not return'}
$afterSearch=ReadProof $map.JoinSearch Join readback
Need ($afterSearch.NativePills -eq 3 -and $afterSearch.Panel.Revision -eq 13 -and (ReadProof $map.JoinSearch Host readback).NativePills -eq 1 -and (LogProof $map.JoinSearch Join) -match 'building=11 .*exact=True picked=True pills=3') 'Personal search or other player inventory mismatch'
foreach($side in 'Host','Join'){
 $beforeRoot="$b/stash98-$($c.Final)-$side";$afterRoot="$b/stash98-$($map.JoinSearch)-$side"
 Need ((Get-FileHash "$beforeRoot/book.bin").Hash -ceq (Get-FileHash "$afterRoot/book.bin").Hash -and
  !(Compare-Object (ReadProof $c.Final $side slot) (ReadProof $map.Together $side slot) -Property File,SHA256)) 'Map testing altered durable transfer history or certified save'
}
$ev=Get-Content "$b/events.txt";$tag=([regex]::Match(($ev|Select-String ' \d{3} Host end'|Select-Object -Last 1).Line,' (\d{3}) Host end')).Groups[1].Value
Need ($tag -and (Get-Content "$b/done.txt" -Raw).Trim() -ceq 'finished') 'Missing complete cleanup'
foreach($a in 'Host','Join'){$ends=@(Get-ChildItem $b -Filter "$tag-$a-exit-*.txt");Need ($ends.Count -eq 1 -and (Get-Content $ends[0].FullName -Raw) -match '^exit=0\s') "Missing $a normal final exit"}
"PASS release recorded cut, ledger, six receipts, native readbacks, movement, final process exits $b"
