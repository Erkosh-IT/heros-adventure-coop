param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$core=Get-Content "$b/npc99-index.json" -Raw|ConvertFrom-Json
if($core.Candidate -cne $CandidateHash -or $core.Status -cne 'CAPTURED'){throw 'Need completed native NPC trial'}
$map=[int]$core.Map;$tpl=[int]$core.Template
function Step($text){& "$PSScriptRoot/Send99.ps1" -Run $r -Lines $text -Wait}
function Read($tag,$role){Get-Content "$b/npc99-$tag-$role/readback.json" -Raw|ConvertFrom-Json}
function Require($c,$s){if(!$c){throw $s}}
$proof=[ordered]@{Candidate=$CandidateHash;Status='RUNNING';Map=$map;Template=$tpl;Starting=$core.After}
function Record{$proof|ConvertTo-Json|Set-Content "$b/npc99-recovery-index.json" -Encoding utf8}
try{
 if(Test-Path "$b/npc99-recovery-index.json"){throw 'Completed or partial persistence trial exists; preserve it'}
 foreach($a in 'Host','Join'){
  $v=Read $core.After $a
  Require ($v.Candidate -ceq $CandidateHash -and $v.Native.Map -eq $map -and $v.Native.Control -and !$v.Native.Dialogue -and !$v.Panel.Pending) 'Missing stable personal pre-save readback'
 }
 $proof.SaveActions=Step "Host npc99 save_$map,Join npc99 save_$map"
 $proof.Saved=Step 'Host wait 4000,Host npc99 pair';Record
 $origin=Read $proof.Saved Join
 $target=@($origin.Native.Npcs|Where-Object {$_.Template -eq $tpl -and $_.Id -eq $tpl -and $_.Point.Visible})
 Require ($target.Count -eq 1 -and $origin.Native.Width -eq 1518 -and $origin.Native.Height -eq 814) 'Need a uniquely identified visible shopkeeper'
 $x=$target[0].Point.X-6;$y=$target[0].Point.TopY+37
 $proof.Talk=Step "Join click $x $y,Join wait 2200,Host npc99 pair"
 $speaking=Read $proof.Talk Join
 if(!$speaking.Native.Greeting -and !$speaking.Native.Interactive -and $speaking.Native.Control){
  $proof.Talk=Step "Join npc99 talk_$tpl,Join wait 2400,Host npc99 pair"
  $speaking=Read $proof.Talk Join
 }
 if($speaking.Native.Greeting -and $speaking.Native.Target.Template -eq $tpl){
  $proof.Talk=Step 'Join key 32 130,Join wait 1100,Host npc99 pair'
  $speaking=Read $proof.Talk Join
 }
 Require ($speaking.Native.Interactive -and $speaking.Native.Target.Template -eq $tpl) 'Need native conversation before map separation'
 $proof.Apart=Step 'Host npc99 enter_1107,Host wait 5000,Host npc99 pair'
 $h=Read $proof.Apart Host;$j=Read $proof.Apart Join
 Require ($h.Native.Map -eq 1107 -and !$h.Native.Dialogue -and $h.Native.Control -and $j.Native.Interactive -and $j.Native.Map -eq $map -and $j.Native.Target.Id -eq $speaking.Native.Target.Id -and $j.PID -eq $speaking.PID) 'Different-map conversation or control was lost'
 $proof.JoinRestart=Step "Join close,Join restart,Join npc99 load_$map"
 $q=Read $proof.JoinRestart Join
 Require ($q.Native.Map -eq $map -and $q.Native.Control -and !$q.Native.Dialogue -and $q.PID -ne $j.PID) 'Fresh Join profile did not unlock dialogue'
 $proof.HostRestart=Step "Host close,Host restart,Host npc99 load_$map"
 $proof.Reloaded=Step 'Host npc99 pair';Record
 & "$PSScriptRoot/../native/Verify-OwnSave.ps1" -Run $r -CandidateHash $CandidateHash -Before $core.Arrival -After $core.After -Saved $proof.Saved -Reloaded $proof.Reloaded
 & "$PSScriptRoot/Verify-Map99.ps1" -Run $r -CandidateHash $CandidateHash
 $proof.Status='PASS';Record
}catch{
 $proof.Status='INCOMPLETE';$proof.Error=$_.Exception.Message;Record;throw
}
