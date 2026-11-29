param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash)
$ErrorActionPreference='Stop'
$lab=(Resolve-Path $Run).Path;$b="$lab/results"
. "$PSScriptRoot/Read-JEvidence.ps1"
$index=Json "$b/regression99-index.json";Need ($index.Candidate -ceq $CandidateHash -and $index.Status -ceq 'CAPTURED') 'Incomplete regression'
$rest=Json "$b/regression99-$($index.Restore)/restore.json"
$campaign=([guid]$rest.Campaign).ToString('N');$seed="$lab/control/test-slots/manifest.json"
Need ($rest.Candidate -ceq $CandidateHash -and $rest.PriorCampaign -ne $rest.Campaign -and $rest.Seed -ceq 'DD220DA07E25553919E616CB3120557F226C8849F9D929284BC333A12171B987' -and $rest.Seed -ceq (Get-FileHash $seed).Hash) 'Wrong campaign or starting fixture'
$manifest=Json $seed
$start=Pair $index.Initial 2 0 0 1
foreach($side in 'Host','Join'){
    $prior="$b/regression99-$($index.Restore)/$side";$preserved=@(Json "$prior/slot.json");$null=Digest $preserved
    foreach($f in $preserved){Need ((Get-FileHash "$prior/Save0/$($f.File)").Hash -ceq $f.SHA256) 'Prior dialogue save backup mismatch'}
    $seedFiles=@($manifest.Members|Where-Object Role -ceq $side)
    Need ($start[$side].Digest -ceq (Digest $seedFiles) -and $start[$side].Book.History.Count -eq 0) 'Starting native slot or shared history differs'
}
$w=Row $index.Writer Host;$deposited=Pair $index.Committed 1 0 1 3
$entry=$deposited.Host.Book.History[0];$req=$entry.Request;$id=([guid]$req.Id).ToString('N')
Need ($id -cne ('0'*32) -and $deposited.Host.Book.History.Count -eq 1 -and $req.Host -and $req.Deposit -and $req.Quantity -eq 1 -and $req.AtRevision -eq 1 -and $req.Intent.Count -eq 2 -and $req.Intent.Slot -ceq $start.Host.Digest) 'Wrong deposit receipt'
Need ($start.Host.Log -cmatch "STASH98 LOADED process=$(([guid]$req.Intent.Writer).ToString('N')) slot=$($start.Host.Digest) pills=2 bag=$($req.Intent.Before)" -and
    $req.Intent.Before -cne $req.Intent.After -and $req.Intent.After -ceq $entry.Save.Bag) 'Receipt does not match the original native bag and expected delta'
Need ($w.V.PID -eq $start.Host.V.PID -and $w.V.NativePills -eq 1 -and $w.Digest -cne $start.Host.Digest -and $w.Log -cmatch "STASH98 SAVED receipt=$id slot=$($w.Digest) pills=1" -and $w.Log -cmatch "STASH98 SAVED id=$id role=Host ") 'Missing native deposit and save'
Need ($deposited.Host.V.PID -ne $w.V.PID -and $deposited.Host.Digest -ceq $w.Digest -and $deposited.Join.Digest -ceq $start.Join.Digest -and $entry.Save.Slot -ceq $w.Digest -and $entry.VerifiedBy -ne $req.Intent.Writer -and
      $deposited.Host.Log -cmatch "STASH98 LOADED process=$(([guid]$entry.VerifiedBy).ToString('N')) slot=$($w.Digest) pills=1 bag=$($entry.Save.Bag)" -and $deposited.Host.Log -cmatch "STASH98 FINAL id=$id ") 'Missing Host fresh native readback and ledger confirmation'
$loot=Pair $index.Loot 1 2 1 3;$saved=Row $index.JoinSaved Join;$last=Pair $index.Reload 1 2 1 3
Need ($loot.Join.V.PID -eq $deposited.Join.V.PID -and $loot.Join.Log.StartsWith($deposited.Join.Log,[StringComparison]::Ordinal)) 'Search was not captured in one native process'
$pid99=$loot.Join.V.PID;$search=$loot.Join.Log.Substring($deposited.Join.Log.Length)
Need ($deposited.Join.Log -match "pid=$pid99 .*map=1301 .*building=11 .*picked=False pills=0" -and $search -match 'PERSONAL BOT selecting native target map=1301 building=11 .*picked=False' -and
    $search -match "COLLECTIBLE QA before-mark pid=$pid99 frame=(\d+) map=1301 building=11 item=23204 count=2 picked=False") 'Native stove interaction or pre-mark reward missing'
$markFrame=$Matches[1]
Need ($search -match "COLLECTIBLE QA after-mark pid=$pid99 frame=$markFrame map=1301 building=11 item=23204 count=2 picked=True") 'Native collected flag missing'
Need ($saved.Log -match 'PERSONAL BOT stock SaveManual requested map=1301') 'Expected an explicit native manual save after search'
Need ($saved.V.PID -eq $pid99 -and $saved.Digest -cne $start.Join.Digest -and $saved.Digest -ceq $last.Join.Digest -and $last.Join.V.PID -ne $pid99 -and $last.Host.V.PID -ne $deposited.Host.V.PID) 'Missing complete Join save and fresh paired reload'
Need ($last.Join.Log -cmatch "STASH98 LOADED process=[0-9a-f]{32} slot=$($last.Join.Digest) pills=2 " -and $last.Join.Log -match 'map=1301 .*building=11 .*exact=True picked=True pills=2' -and
      $last.Host.Log -cmatch "STASH98 LOADED process=[0-9a-f]{32} slot=$($w.Digest) pills=1 " -and $last.Host.Log -match 'map=1301 .*building=11 .*exact=True picked=True pills=1') 'Fresh native bag or collected flags disagree'
foreach($h in $loot.Host,$last.Host){Need ($h.BookHash -ceq $deposited.Host.BookHash -and $h.Digest -ceq $w.Digest) 'Unintended Host inventory or stash change'}
$verdict=[ordered]@{Status='PASS';Candidate=$CandidateHash;Campaign=$campaign;StashReceipt=$id;Revision=3;Stash=1;HostPills=1;JoinPills=2;
    HostSlot=$last.Host.Digest;JoinSlot=$last.Join.Digest;HostPID=$last.Host.V.PID;JoinPID=$last.Join.V.PID;JoinNativeSearchFrame=$markFrame;SavedDialogueSlots=$rest.PreviousNativeMembers}
$file="$b/regression99-verdict.json"
if(!(Test-Path -LiteralPath $file)){
    $tmp="$file.$([guid]::NewGuid().ToString('N')).tmp"
    [IO.File]::WriteAllText($tmp,($verdict|ConvertTo-Json))
    try{[IO.File]::Move($tmp,$file)}
    catch [IO.IOException]{if(!(Test-Path -LiteralPath $file)){throw}}
    finally{if(Test-Path -LiteralPath $tmp){[IO.File]::Delete($tmp)}}
}
$existing=Json $file
foreach($field in $verdict.Keys){Need ($existing.$field -ceq $verdict[$field]) "Recorded J verdict differs at $field"}
"PASS native Host deposit, independent Join stove reward, two fresh native saves and unchanged authenticated stash"
