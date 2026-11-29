param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$step="$PSScriptRoot/Step-Lab.ps1"
$seq=Get-Content "$b/sequence98-verdict.json" -Raw|ConvertFrom-Json
if($seq.Status -cne 'PASS' -or $seq.Candidate -cne $CandidateHash){throw 'Need certified initial four transfers'}
function ProofDir($t,$a){"$b/stash98-$t-$a"}
function V($t,$a){Get-Content "$(ProofDir $t $a)/readback.json" -Raw|ConvertFrom-Json}
function Book($t){Get-Content "$(ProofDir $t Host)/book.json" -Raw|ConvertFrom-Json}
function Expect($x,$msg){if(!$x){throw $msg}}
function MatchPair($h,$j,$s,$v){
 for($n=0;$n -lt 4;$n++){
    $t=& $step -Run $r -HostAction open -JoinAction open;$a=V $t Host;$q=V $t Join
    if($a.Candidate -ceq $CandidateHash -and $q.Candidate -ceq $CandidateHash -and $a.NativePills -eq $h -and $q.NativePills -eq $j -and
        $a.Panel.Revision -eq $v -and $q.Panel.Revision -eq $v -and $a.Panel.Available -eq $s -and $q.Panel.Available -eq $s -and
        !$a.Panel.Pending -and !$q.Panel.Pending -and $a.Panel.Reserved -eq 0 -and $q.Panel.Reserved -eq 0 -and $a.Panel.Ready -and $q.Panel.Ready){return $t}
 }
 throw "Expected final pair $h $j $s $v"
}
function Slot($t,$a){$value=Get-Content "$(ProofDir $t $a)/slot.json" -Raw|ConvertFrom-Json;$value}
$proof=[ordered]@{Candidate=$CandidateHash;Status='RUNNING'}
try{
 $t=& $step -Run $r -HostAction deposit
 $ids=@($seq.Transfers|ForEach-Object {$_.Id})
 for($n=0;$n -lt 4;$n++){
    $matches98=[regex]::Matches((Get-Content "$(ProofDir $t Host)/BepInEx.log" -Raw),'STASH98 SAVED receipt=([a-f0-9]{32}) slot=[A-F0-9]{64} pills=1')|Where-Object {$_.Groups[1].Value -notin $ids}
    if($matches98){break};$t=& $step -Run $r -HostAction snapshot
 }
 Expect ($matches98.Count -gt 0) 'Unfunded cut scenario';$proof.FundSaved=$t
 $null=& $step -Run $r -Restart Host -HostAction load
 $before=MatchPair 1 0 1 11;$proof.Before=$before
 $cut=& $step -Run $r -JoinAction cut;$proof.Cut=$cut
 $c=Get-Content "$(ProofDir $cut Join)/cut.json" -Raw|ConvertFrom-Json;$id=([guid]$c.Receipt).ToString('N')
 Expect ($id -notin $ids -and $c.NativePills -eq 1 -and $c.Boundary -ceq 'DurableApplied' -and $c.Candidate -ceq $CandidateHash -and $c.ExitCode -ne 0) 'Missing pre-save cut'
 $pre=Slot $before Join;$dead=Slot $cut Join
 Expect ($pre.Count -eq 16 -and $dead.Count -eq 16 -and !(Compare-Object $pre $dead -Property File,SHA256)) 'Cut modified disk'
 $held=& $step -Run $r -HostAction snapshot;$proof.Held=$held
 $h=V $held Host;$ledger=Book $held;$receipt=$ledger.History[-1]
 Expect (([guid]$receipt.Request.Id).ToString('N') -ceq $id -and !$receipt.Request.Host -and !$receipt.Request.Deposit -and $receipt.Request.Quantity -eq 1 -and !$receipt.Save -and [guid]$receipt.VerifiedBy -eq [guid]::Empty -and $h.Panel.Reserved -eq 1) 'Missing original reservation'
 $null=& $step -Run $r -Stopped Host
 $recover=& $step -Run $r -StartRole Join -JoinAction load;$proof.BeforeReplay=$recover
 $q=V $recover Join
 Expect ($q.PID -ne $c.PID -and $q.NativePills -eq 0 -and !(Compare-Object $pre (Slot $recover Join) -Property File,SHA256)) 'Original zero-pill disk checkpoint not restored'
 $null=& $step -Run $r -StartRole Host -HostAction load
 $replayed=$null
 for($n=0;$n -lt 5;$n++){
    $t=& $step -Run $r -JoinAction snapshot;$log=Get-Content "$(ProofDir $t Join)/BepInEx.log" -Raw
    if($log -match "STASH98 SAVED receipt=$id slot=([A-F0-9]{64}) pills=1"){$replayed=$t;$savedSlot=$Matches[1];break}
 }
 Expect $replayed 'Bounded replay did not save the original receipt'
 $proof.Replay=$replayed
 $null=& $step -Run $r -Restart Join -JoinAction load
 $final=MatchPair 1 1 0 13;$proof.Final=$final;$book=Book $final;$rec=$book.History[-1]
 Expect ($book.History.Count -eq 6 -and ([guid]$rec.Request.Id).ToString('N') -ceq $id -and $rec.Request.Intent.Writer -ceq $receipt.Request.Intent.Writer -and $rec.Request.Intent.Slot -ceq $receipt.Request.Intent.Slot -and $rec.Save.Slot -ceq $savedSlot -and [guid]$rec.Replay -ne [guid]::Empty -and [guid]$rec.VerifiedBy -ne [guid]::Empty -and [guid]$rec.VerifiedBy -ne [guid]$rec.Replay -and [guid]$rec.Replay -ne [guid]$rec.Request.Intent.Writer -and !(Compare-Object (Slot $replayed Join) (Slot $final Join) -Property File,SHA256) -and !(Compare-Object (Slot $before Host) (Slot $final Host) -Property File,SHA256)) 'Fresh ledger/native proof failed'
 $a=V $final Join;Expect ($a.PID -ne $q.PID -and $a.PID -ne $c.PID) 'Missing third Join process'
 $proof.Id=$id;$proof.Status='PASS'
}catch{$proof.Status='FAIL';$proof.Error=$_.Exception.Message;throw}
finally{$proof|ConvertTo-Json -Depth 4|Set-Content "$b/cut98-verdict.json" -Encoding UTF8}
"PASS original interrupted Join grant replay $id"
