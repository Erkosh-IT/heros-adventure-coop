param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,[switch]$VerifyRecorded)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if((Split-Path $r) -cne "$mod\build"){throw 'Unrecognized lab'}
. "$PSScriptRoot/Read-JEvidence.ps1"
$j=Json "$b/regression99-verdict.json";$campaign=$j.Campaign
Need ($j.Status -ceq 'PASS' -and $j.Candidate -ceq $CandidateHash -and $j.Revision -eq 3 -and $j.HostPills -eq 1 -and $j.JoinPills -eq 2 -and $j.Stash -eq 1) 'Need verified post-J deposit and independent personal stove reward'
$firstIndex=Json "$b/regression99-index.json";$start=Pair $firstIndex.Reload 1 2 1 3
$first=$start.Host.Book.History[0]
Need ($start.Host.Book.History.Count -eq 1 -and ([guid]$first.Request.Id).ToString('N') -ceq $j.StashReceipt -and $start.Host.Digest -ceq $j.HostSlot -and $start.Join.Digest -ceq $j.JoinSlot) 'Prior signed deposit and fresh native proof differ'
$path="$b/withdraw99-index.json"
if(!$VerifyRecorded){
    Need (!(Test-Path $path) -and !(Test-Path "$b/done.txt")) 'Use recorded evidence or a fresh lab'
    [xml]$w=Get-Content "$r/Dual.wsb" -Raw
    Need ($w.Configuration.Networking -ceq 'Disable' -and $w.Configuration.ClipboardRedirection -ceq 'Disable' -and (Json "$r/control/qa98.json").Candidate -ceq $CandidateHash) 'Unexpected runtime target'
    $step="$mod/playable98/qa/Step-Lab.ps1";$x=[ordered]@{Candidate=$CandidateHash;Status='RUNNING'}
    try{
        $x|ConvertTo-Json|Set-Content $path -Encoding UTF8
        $x.Apply=& $step -Run $r -HostAction withdraw
        $writer=$x.Apply;$id=$null
        for($i=0;$i -lt 4;$i++){
            $log=[IO.File]::ReadAllText("$b/stash98-$writer-Host/BepInEx.log")
            foreach($m in [regex]::Matches($log,'STASH98 SAVED receipt=([a-f0-9]{32}) slot=[A-F0-9]{64} pills=2')){
                $candidate=$m.Groups[1].Value
                if($candidate -cne $j.StashReceipt -and $log -cmatch "STASH98 SAVED id=$candidate role=Host item=23204 quantity=1 deposit=False "){$id=$candidate;break}
            }
            if($id){break}
            if($log -match 'STASH98 (FAILED|HOLD)' -or (Json "$b/stash98-$writer-Host/readback.json").Panel.Transfer -ceq 'Inventory or checkpoint changed; save and reload'){throw 'Withdraw refused; keep the recorded state'}
            $writer=& $step -Run $r -HostAction snapshot
        }
        Need $id 'No distinct fully saved Host withdrawal'
        $x.Id=$id;$x.Writer=$writer
        $x.Fresh=& $step -Run $r -Restart Host -HostAction load
        for($i=0;$i -lt 4;$i++){
            $t=& $step -Run $r -HostAction open -JoinAction open
            $both=@(foreach($s in 'Host','Join'){Json "$b/stash98-$t-$s/readback.json"})
            $settled=@($both|Where-Object {$_.NativePills -eq 2 -and $_.Panel.Local -eq 2 -and $_.Panel.Revision -eq 5 -and $_.Panel.Available -eq 0 -and $_.Panel.Reserved -eq 0 -and !$_.Panel.Pending -and $_.Panel.Ready})
            if($settled.Count -eq 2){$x.Final=$t;break}
        }
        Need $x.Final 'No settled revision 5'
        $x.Status='CAPTURED';$x|ConvertTo-Json|Set-Content $path -Encoding UTF8
    }catch{$x.Status='FAIL';$x.Error=$_.Exception.Message;$x|ConvertTo-Json|Set-Content $path -Encoding UTF8;throw}
}
$x=Json $path
Need ($x.Status -ceq 'CAPTURED' -and $x.Candidate -ceq $CandidateHash -and $x.Id -cmatch '^[a-f0-9]{32}$' -and $x.Id -cne $j.StashReceipt) 'Incomplete withdrawal'
$applied=Row $x.Apply Host;$writer=Row $x.Writer Host;$fresh=Row $x.Fresh Host;$final=Pair $x.Final 2 2 0 5
$entries=$final.Host.Book.History;$entry=$entries[1];$req=$entry.Request;$id=$x.Id;$digest=$writer.Digest
Need ($entries.Count -eq 2 -and (ConvertTo-Json $entries[0] -Compress -Depth 10) -ceq (ConvertTo-Json $first -Compress -Depth 10) -and
    ([guid]$req.Id).ToString('N') -ceq $id -and $req.Host -and !$req.Deposit -and $req.Quantity -eq 1 -and $req.AtRevision -eq 3 -and $req.Intent.Count -eq 1 -and $req.Intent.Slot -ceq $j.HostSlot -and $req.Intent.Before -ceq $first.Save.Bag) 'Signed history does not bind original deposit and distinct Host withdrawal'
Need ($applied.V.Action -ceq 'withdraw' -and $applied.V.PID -eq $start.Host.V.PID -and $writer.V.PID -eq $applied.V.PID -and $writer.V.NativePills -eq 2 -and $digest -cne $start.Host.Digest -and
    $writer.Log -cmatch "STASH98 SAVED receipt=$id slot=$digest pills=2" -and $writer.Log -cmatch "STASH98 SAVED id=$id role=Host item=23204 quantity=1 deposit=False ") 'Missing native withdrawal writer proof'
Need ($fresh.V.PID -ne $writer.V.PID -and $fresh.V.PID -eq $final.Host.V.PID -and $fresh.V.NativePills -eq 2 -and $fresh.Digest -ceq $digest -and $final.Host.Digest -ceq $digest -and
    $entry.Save.Slot -ceq $digest -and $req.Intent.After -ceq $entry.Save.Bag -and $entry.VerifiedBy -ne $req.Intent.Writer -and
    $final.Host.Log -cmatch "STASH98 LOADED process=$(([guid]$entry.VerifiedBy).ToString('N')) slot=$digest pills=2 bag=$($entry.Save.Bag)" -and
    $final.Host.Log -cmatch "STASH98 FINAL id=$id role=Host item=23204 quantity=1 deposit=False revision=5 available=0 reserved=0") 'Missing fresh Host and final ledger readbacks'
Need ($final.Join.V.PID -eq $start.Join.V.PID -and $final.Join.Digest -ceq $j.JoinSlot) 'Join inventory or saved files changed'
$verdict=[ordered]@{Status='PASS';Candidate=$CandidateHash;Campaign=$campaign;OriginalDeposit=$j.StashReceipt;Withdrawal=$id;Host=2;Join=2;Available=0;Reserved=0;Revision=5;HostSlot=$digest;JoinSlot=$j.JoinSlot;Writer=$writer.V.PID;Reader=$fresh.V.PID;Final=$x.Final}
if($VerifyRecorded){
    $prior=Json "$b/withdraw99-verdict.json"
    foreach($field in $verdict.Keys){Need ($prior.$field -ceq $verdict[$field]) "Recorded withdrawal verdict differs at $field"}
}else{$verdict|ConvertTo-Json|Set-Content "$b/withdraw99-verdict.json" -Encoding UTF8}
'PASS post-J native Host withdrawal, distinct signed receipt, fresh native Host=2 / unchanged Join=2 / shared=0'
