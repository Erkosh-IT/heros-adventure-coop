# Called by the single lab pilot after the NPC persistence trial and normal closure of both games.
param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if((Split-Path $r) -cne "$mod\build" -or (Test-Path "$b/done.txt") -or (Test-Path "$b/regression99-index.json")){throw 'A live disposable lab with no previous J trial is required'}
$lab=Get-Content "$r/control/npc99.json" -Raw|ConvertFrom-Json
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
if($lab.Candidate -cne $CandidateHash -or $wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Incorrect candidate or isolation'}
$send="$PSScriptRoot/../qa/Send99.ps1";$step="$mod/playable98/qa/Step-Lab.ps1"
foreach($file in 'Guest-Restore99.ps1','Guest-LoadTemple99.ps1'){
    $helper="$r/control/$file"
    if(Test-Path $helper){
        if((Get-FileHash $helper).Hash -cne (Get-FileHash "$PSScriptRoot/$file").Hash){throw 'Unrecognized checkpoint helper'}
    }else{Copy-Item -LiteralPath "$PSScriptRoot/$file" -Destination $helper}
}
$index=[ordered]@{Candidate=$CandidateHash;Status='RUNNING'}
function Index{$index|ConvertTo-Json -Depth 5|Set-Content "$b/regression99-index.json" -Encoding UTF8}
function GetRead($tag,$s){Get-Content "$b/stash98-$tag-$s/readback.json" -Raw|ConvertFrom-Json}
function Pair($h,$j,$a,$v){
    for($attempt=0;$attempt -lt 4;$attempt++){
        $t=& $step -Run $r -HostAction open -JoinAction open
        $hostRead=GetRead $t Host;$joinRead=GetRead $t Join
        $ok=$hostRead.NativePills -eq $h -and $joinRead.NativePills -eq $j -and $hostRead.Campaign -ceq $joinRead.Campaign
        foreach($d in $hostRead,$joinRead){$p=$d.Panel;$ok=$ok -and $d.Candidate -ceq $CandidateHash -and $p.Ready -and $p.Open -and $p.Selected -and !$p.Pending -and $p.Reserved -eq 0 -and $p.Revision -eq $v -and $p.Available -eq $a}
        if($ok){return $t}
    }
    throw "Paired games did not settle at Host=$h Join=$j stash=$a revision=$v"
}
Index
try{
    $index.Restore=& $send -Run $r -Lines 'Host npc99 restorej' -Wait;Index
    $null=& $send -Run $r -Lines 'Host restart,Join restart,Join npc99 loadj' -Wait
    $null=& $step -Run $r -HostAction load -JoinAction snapshot
    $index.Initial=Pair 2 0 0 1;Index
    $t=& $step -Run $r -HostAction deposit;$index.Deposit=$t
    $saved=$false
    for($i=0;$i -lt 5;$i++){
        $log=[IO.File]::ReadAllText("$b/stash98-$t-Host/BepInEx.log")
        if($log -match 'STASH98 SAVED receipt=([a-f0-9]{32}) slot=[A-F0-9]{64} pills=1'){
            $id=$Matches[1]
            if($log -cmatch "STASH98 SAVED id=$id role=Host "){$saved=$true;break}
        }
        if($log -match 'STASH98 (HOLD|FAILED)' -or (GetRead $t Host).Panel.Transfer -ceq 'Inventory or checkpoint changed; save and reload'){throw 'Deposit unavailable; retained preimages and captured reason'}
        $t=& $step -Run $r -HostAction snapshot
    }
    if(!$saved){throw 'No fully recorded native Host deposit'}
    $index.Writer=$t;Index
    $null=& $step -Run $r -Restart Host -HostAction load
    $index.Committed=Pair 1 0 1 3;Index
    $null=& $step -Run $r -HostAction close -JoinAction close
    $index.Search=& $step -Run $r -JoinAction search
    $index.Loot=Pair 1 2 1 3;Index
    $null=& $step -Run $r -JoinAction close
    $index.SaveCommand=& $send -Run $r -Lines 'Join op92 save' -Wait
    $orig=Get-Content "$b/stash98-$($index.Initial)-Join/slot.json" -Raw|ConvertFrom-Json
    $disk=$false
    for($i=0;$i -lt 5;$i++){
        $t=& $step -Run $r -JoinAction snapshot
        $current=Get-Content "$b/stash98-$t-Join/slot.json" -Raw|ConvertFrom-Json
        if($current.Count -eq 16 -and (Compare-Object $orig $current -Property File,SHA256) -and (GetRead $t Join).NativePills -eq 2){
            $disk=$true;break
        }
    }
    if(!$disk){throw 'Manual Save0 did not change the native Join checkpoint'}
    $index.JoinSaved=$t;Index
    $null=& $step -Run $r -Restart Both -HostAction load -JoinAction load
    $index.Reload=Pair 1 2 1 3;$index.Status='CAPTURED';Index
    & "$PSScriptRoot/Verify-J.ps1" -Run $r -CandidateHash $CandidateHash
}catch{
    $index.Status='FAIL';$index.Error=$_.Exception.Message;Index
    throw
}
