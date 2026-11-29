param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$p=Get-Content "$b/npc99-recovery-index.json" -Raw|ConvertFrom-Json
function Read($t,$a){$v=Get-Content "$b/npc99-$t-$a/readback.json" -Raw|ConvertFrom-Json
 if($v.Candidate -cne $CandidateHash -or $v.Role -cne $a){throw 'Incorrect bound evidence'};$v}
function Need($x,$m){if(!$x){throw $m}}
Need ($p.Candidate -ceq $CandidateHash) 'Wrong campaign'
$talk=Read $p.Talk Join;$j=Read $p.Apart Join;$h=Read $p.Apart Host;$q=Read $p.JoinRestart Join
Need ($talk.Native.Target.Template -eq $p.Template -and $talk.Native.Target.Id -eq $j.Native.Target.Id -and $talk.Native.Interactive -and $j.Native.Interactive -and $j.Native.Closes -eq $talk.Native.Closes -and $j.PID -eq $talk.PID -and $j.Native.Map -eq $p.Map) 'The same conversation was not maintained'
Need ($h.Native.Map -ne $j.Native.Map -and $h.Native.Control -and !$h.Native.Dialogue -and $q.PID -ne $j.PID -and $q.Native.Map -eq $p.Map -and $q.Native.Control -and !$q.Native.Dialogue) 'Map change or fresh Join lock mismatch'
foreach($role in 'Host','Join'){
 $restart=if($role -ceq 'Host'){$p.HostRestart}else{$p.JoinRestart}
 $launched=@(Get-ChildItem $b -File -Filter "$restart-$role-process-*.json")
 Need ($launched.Count -eq 1) "Missing process record for $role restart"
 $writer=Get-Content $launched[0].FullName -Raw|ConvertFrom-Json
 $exit=Get-Content "$b/$restart-$role-exit-$($writer.Attempt).txt" -Raw
 Need ($writer.PID -eq (Read $p.Saved $role).PID -and $writer.Account -ceq "Hero$role" -and $exit -cmatch '^exit=0 utc=') "No normal exit from the actual $role save writer"
 $old=Read $p.Talk $role;$different=Read $p.Apart $role
 $l=Get-Content "$b/npc99-$($p.Apart)-$role/BepInEx.log" -Raw
 $begin=$l.IndexOf("NPC99 OBSERVED role=$role frame=$($old.Frame) nonce=$($old.Nonce)",[StringComparison]::Ordinal)
 $end=$l.IndexOf("NPC99 OBSERVED role=$role frame=$($different.Frame) nonce=$($different.Nonce)",[StringComparison]::Ordinal)
 Need ($old.PID -eq $different.PID -and $begin -ge 0 -and $end -gt $begin) "No $role process-bound map transition"
 $interval=$l.Substring($begin,$end-$begin)
 $latest=[regex]::Matches($interval,'CHARACTER (CREATED|CLEANED) gen=\d+ map=\d+ object=-?\d+')|Select-Object -Last 1
 Need ($latest -and $latest.Groups[1].Value -ceq 'CLEANED') "Different-map peer still present or missing its teardown on $role"
 $final=Read $p.Reloaded $role
 $saved=Read $p.Saved $role
 Need ($final.PID -ne $saved.PID -and $final.Native.Map -eq $p.Map -and ($final.Native.Grid -join ',') -ceq ($saved.Native.Grid -join ',') -and $final.Native.Control -and !$final.Native.Dialogue -and $final.Panel.Visible) "No fresh unlocked $role at the saved native location"
 $log=Get-Content "$b/npc99-$($p.Reloaded)-$role/BepInEx.log" -Raw
 $last=[regex]::Matches($log,"CHARACTER (CREATED|CLEANED) gen=\d+ map=$($p.Map) object=-?\d+") |Select-Object -Last 1
 Need ($last -and $last.Groups[1].Value -ceq 'CREATED') "Matching map did not restore remote character on $role"
}
@{Status='PASS';Candidate=$CandidateHash;Apart=$p.Apart;Join=$p.JoinRestart;Together=$p.Reloaded}|ConvertTo-Json|Set-Content "$b/npc99-map-reconnect.json"
'PASS separated-map local dialogue and fresh-process reconnect'
