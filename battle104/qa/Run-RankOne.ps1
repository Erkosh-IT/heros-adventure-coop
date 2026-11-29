param([Parameter(Mandatory)][string]$Run,[switch]$ResumeSeed)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path;$r=(Resolve-Path $Run).Path;$c="$r/control";$b="$r/results"
$pin=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json
$primary=Get-Content "$b/battle104-verdict.json" -Encoding UTF8 -Raw|ConvertFrom-Json
if($primary.Status -cne 'PASS' -or $primary.Pilot -cne $pin.Pilot){throw 'Verified rank-two capture required'}
$file="$b/battle104-rank-one.json"
$e=[ordered]@{Status='RUNNING';Pilot=$pin.Pilot;Core=$pin.Candidate;PrimaryPost=$primary.Index.Post}
if($ResumeSeed){
    $prior=Get-Content $file -Raw|ConvertFrom-Json
    if($prior.Status -cne 'FAIL' -or $prior.Pilot -cne $pin.Pilot -or $prior.Source -or !$prior.Seed -or
       !(Test-Path "$b/rank-one-$($prior.Seed)/restored.json")){throw 'Only a failed initial secondary startup can be resumed'}
    [IO.File]::Copy($file,"$file.failed-$($prior.Restart).json")
    $e.Closed=$prior.Closed;$e.Seed=$prior.Seed
}elseif(Test-Path $file){throw 'Preserve the recorded control'}
function Save{$e|ConvertTo-Json|Set-Content -Encoding UTF8 $file}
function Step($name,$cmd){$v=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $cmd -Wait;$e[$name]=$v;Save}
function Read($t,$role){Get-Content "$b/npc99-$t-$role/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
function PairUntil($key,$condition){
    for($i=0;$i -lt 4;$i++){
        Step $key 'Host npc99 pair'
        $h=Read $e[$key] Host;$j=Read $e[$key] Join
        if(&$condition $h $j){return}
    }
    throw "Both native clients did not reach $key"
}
try{
    Save
    if(!$ResumeSeed){
    Step Closed 'Host close,Join close'
    foreach($role in 'Host','Join'){
        $exit=Get-ChildItem $b -Filter "$($e.Closed)-$role-exit-*.txt"
        if((Get-Content $exit.FullName -Raw) -notmatch '^exit=0\s'){throw "$role failed to close normally"}
    }
    $old="$m/battle103/qa/bin/HerosAdventureCoop.QA.NpcActions.dll"
    if((Get-FileHash $old).Hash -cne '73BF214A44FB681A52337B2DF083948E04E9A5B43A4E3EDA3C4CAF072FEDCECA'){throw 'Rank-one observer changed'}
    [IO.File]::Copy($old,"$c/rank-one-observer.dll")
    [IO.File]::Copy("$PSScriptRoot/Guest-SecondaryBuild.ps1","$c/Guest-Restore99.ps1")
    [IO.File]::Copy("$m/npc99/regression/Guest-LoadTemple99.ps1","$c/Guest-LoadTemple99.ps1")
    [IO.File]::WriteAllText("$c/learn102-fixture.flag",'secondary volunteer: native rank one')
    @{Post=$primary.Index.Post;Pilot=$pin.Pilot;PreviousObserver=$pin.Observer}|ConvertTo-Json|Set-Content "$c/secondary-build.json" -Encoding ASCII
    Step Seed 'Host npc99 restorej'
    }else{
        Step RecoveryClose 'Host close,Join close'
    }
    $cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
    if($cfg.Candidate -cne $pin.Candidate -or $cfg.Observer -cne $pin.Observer){throw 'Unrecognized original observer configuration'}
    [IO.File]::Copy("$c/npc99.json","$r/primary-npc99-before-rankone.json")
    $cfg.Observer=(Get-FileHash "$c/rank-one-observer.dll").Hash
    if($cfg.Observer -cne '73BF214A44FB681A52337B2DF083948E04E9A5B43A4E3EDA3C4CAF072FEDCECA'){throw 'Expected archived rank-one observer'}
    $cfg|ConvertTo-Json|Set-Content "$c/npc99.json" -Encoding ASCII
    Step Restart 'Host restart,Join restart'
    Step Load 'Host npc99 load_20310,Join npc99 loadj'
    PairUntil Source {param($h,$j) $h.Native.Control -and $j.Native.Control -and $h.Native.Map -eq 20310 -and $j.Native.Map -eq 1301}
    Step Learn 'Join npc99 learn102'
    $j=Read $e.Learn Join
    if(!$j.Battle.DonorSkill.Invoked -or @($j.Battle.DonorSkill.Skills|Where-Object {$_.Id -eq 40202 -and $_.Level -eq 1}).Count -ne 1){throw 'Missing rank-one acquisition'}
    Step Travel 'Host npc99 twophysician'
    PairUntil Before {param($h,$j) $h.Native.Control -and $j.Native.Control -and $h.Native.Map -eq 20507 -and $j.Native.Map -eq 20507}
    Step Start 'Host npc99 duel'
    PairUntil Invited {param($h,$j) $h.Battle.HostState -and $j.Battle.Invitation -and [guid]$j.Battle.Invitation -ne [guid]::Empty}
    Step Consent 'Join npc99 consent'
    Step Volunteer 'Join npc99 volunteer,Host npc99 observe'
    Step Trial 'Host npc99 trial'
    PairUntil Attached {param($h,$j) $j.Battle.RemoteState -and ($j.Battle.RemoteState|ConvertFrom-Json).actors.Count -eq 3}
    $e.Status='CAPTURED';Save
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
& "$PSScriptRoot/Verify-RankOne.ps1" -Run $r -Pilot $pin.Pilot -Core $pin.Candidate -OutputDirectory $b
