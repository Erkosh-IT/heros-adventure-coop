param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$Pilot,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$Core,[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
if(!$OutputDirectory){$OutputDirectory=$b}
function Json($f){Get-Content -LiteralPath $f -Raw -Encoding UTF8|ConvertFrom-Json}
function Read($tag,$role){Json "$b/npc99-$tag-$role/readback.json"}
function Tag($f){(Get-Content "$r/$f.txt" -Raw).Trim()}
function Need($ok,$why){if(!$ok){throw $why}}
function Skill($row){@($row.Battle.DonorSkill.Skills|Where-Object {$_.Id -eq 40202})}
function Slot($tag,$role){@(Json "$b/npc99-$tag-$role/slot.json"|Sort-Object File)}
[xml]$sandbox=Get-Content "$r/Dual.wsb" -Raw
Need ($sandbox.Configuration.Networking -ceq 'Disable' -and $sandbox.Configuration.ClipboardRedirection -ceq 'Disable') 'Sandbox isolation missing'
$i=Json "$b/battle102-$($Pilot.Substring(0,8))-skill.json"
Need ($i.Core -ceq $Core -and $i.Pilot -ceq $Pilot -and $i.After -and $i.HostPID -ne $i.JoinPID) 'Missing candidate-bound paired result'
$old=Read (Tag 'donor-before-tag') Join;$learned=Read (Tag 'donor-after-tag') Join
Need ($learned.PID -eq $old.PID -and $learned.Battle.DonorSkill.Invoked -and $old.Battle.DonorSkill.NativeCharacter -eq $learned.Battle.DonorSkill.NativeCharacter -and !(Skill $old) -and (Skill $learned).Level -eq 1) 'Native personal acquisition missing'
foreach($role in 'Host','Join'){
 $installed=Json "$b/battle100-$role-$($Pilot.Substring(0,12))-installed.json";$s=Read $i.Seed $role
 Need ($installed.Pilot -ceq $Pilot -and $installed.Candidate -ceq $Core -and $s.Role -ceq $role -and $s.Candidate -ceq $Core -and $s.PID -eq $i.($role+'PID') -and $s.Native.Control -and $s.Native.Map -eq 20310 -and $s.Battle.ExternalPilot) "Fresh $role build mismatch"
 $save=Slot (Tag 'fixture-saved') $role;$load=Slot $i.Seed $role
 Need ($save.Count -eq 16 -and $load.Count -eq 16 -and !(Compare-Object $save $load -Property File,SHA256)) "$role native save members changed before fresh read"
}
$j=Read $i.Seed Join;$h=Read $i.Seed Host;$owned=Skill $j
Need ($j.PID -ne $old.PID -and $j.Campaign -ceq $h.Campaign -and !$j.Battle.DonorSkill.Invoked -and $owned.Level -eq 1 -and $owned.Owner -eq $j.Battle.DonorSkill.NativeCharacter -and $owned.Instance -gt 0 -and $owned.EpCost -gt 0 -and !(Skill $h)) 'Skill not independently learned and owned by fresh Join'
$trial=(Read $i.Trial Host).Battle.LastTrial|ConvertFrom-Json
Need ($trial.LocalActorId -eq -1 -and $trial.Status -ceq 'ATTACHED_BOUNDED_MATCH' -and $trial.ProjectedSkill -eq 40202 -and $trial.ProjectedSkillLevel -eq 1 -and $trial.ProjectedSkillPointer -gt 0) 'Temporary skill projection does not match the donor'
$proof="$($trial.DonorDescriptor);40202/1;$($trial.Matched)"
foreach($role in 'Host','Join'){
 $v=Read $i.Volunteer $role
 Need ($v.PID -eq $i.($role+'PID') -and ($v.Battle.ActionGate|ConvertFrom-Json).DonorProof -ceq $proof) "$role volunteer proof differs from the native projection"
}
$a=Read $i.After Host;$z=Read $i.After Join
Need ($a.PID -eq $h.PID -and $z.PID -eq $j.PID -and $a.Native.Control -and $z.Native.Control -and $a.Native.Roaming -and $z.Native.Roaming) 'Paired return to gameplay missing'
$gate=$a.Battle.ActionGate|ConvertFrom-Json;$id=[guid]$i.Encounter
$tickets=@($gate.History|Where-Object {[guid]$_.Encounter -eq $id})
Need (@($tickets|Group-Object Ticket|Where-Object Count -ne 1).Count -eq 0) 'Duplicate commit'
$hits=@($tickets|Where-Object {$_.Actor -eq -1 -and $_.Target -eq 20047 -and $_.Choice -ceq 'attack:20047:40202' -and $_.Skill -eq 40202 -and $_.SkillLevel -eq 1})
Need ($hits.Count -eq 1) 'Expected one skill-specific native Join cast'
$hit=$hits[0]
Need ($hit.NativeEpCost -eq $owned.EpCost -and $hit.EPBefore-$hit.EPAfter -eq $hit.NativeEpCost -and $hit.HPBefore -gt 0 -and $hit.HPAfter -lt $hit.HPBefore -and $hit.DamageEvents -ge 1 -and $hit.Event -ne 0 -and $hit.CastSkillOwner -eq $trial.ProjectedOwnerPointer -and $hit.CastSkillPointer -eq $trial.ProjectedSkillPointer) 'Wrong owner, target, skill, native resource cost or damage'
$rows=@(Get-Content "$b/npc99-$($i.After)-Host/battle100.ndjson"|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $a.PID -and $_.encounter -and [guid]$_.encounter -eq $id})
$damage=@($rows|Where-Object {$_.kind -ceq 'damage' -and $_.details.actor -eq -1 -and $_.details.target -eq 20047})
Need (@($rows|Where-Object {$_.kind -ceq 'battle-complete' -and $_.details -ceq 'Win'}).Count -eq 1 -and ($damage|ForEach-Object {$_.details.amount}|Measure-Object -Sum).Sum -eq $hit.HPBefore-$hit.HPAfter) 'Damage or victory missing from independent native trace'
$records=@($rows|Where-Object kind -ceq 'state'|ForEach-Object details)
$snap=0;$post=$false;$win=$false;$revision=0;$short=$id.ToString('N')
foreach($line in Get-Content "$b/npc99-$($i.After)-Join/BepInEx.log" -Encoding UTF8){
 if($line -cmatch "BATTLE100 REMOTE encounter=$short revision=(\d+) native=(.+)$"){
  $sequence=[long]$Matches[1];$raw=$Matches[2];Need ($sequence -gt $revision) 'Remote revision reordered';$revision=$sequence
 }elseif($line -cmatch "BATTLE100 CLOSED encounter=$short native=(.+)$"){$raw=$Matches[1]}else{continue}
 Need ($raw -cin $records) 'Remote snapshot differs from native state'
 $st=$raw|ConvertFrom-Json;$snap++
 $dealer=$null;$enemy=$null
 foreach($row in $st.actors){if($row[0] -eq -1){$dealer=$row};if($row[0] -eq 20047){$enemy=$row}}
 if($dealer -and $enemy -and $dealer[8] -eq $hit.EPAfter -and $enemy[6] -eq $hit.HPAfter){$post=$true}
 if($st.outcome -ceq 'Win'){$win=$true}
}
Need ($snap -gt 1 -and $post -and $win) 'Join did not see the native EP, HP and Win'
$choice=@(Get-ChildItem "$b/npc99-$($i.After)-Join" -File -Filter "battle101-gueststrike-$($j.PID)-*.json"|ForEach-Object {
 $x=Json $_.FullName
 if($x.Stage -ceq 'action' -and $x.Choice -ceq $hit.Choice -and [guid]$x.Encounter -eq $id -and $x.Panel.Visible -and @($x.Panel.Labels.Value) -ccontains 'Luohan Fist on Shopkeeper' -and @(($x.Gate|ConvertFrom-Json).Options) -ccontains $hit.Choice -and (Test-Path ($_.FullName -replace '\.json$','.png'))){$_.BaseName}
})
Need ($choice.Count -ge 1) 'No actual Join UI selection capture'
$cleanup=$a.Battle.LastTrial|ConvertFrom-Json
Need ($null -ne $cleanup.Registered -and !$cleanup.Registered -and $cleanup.Registry -eq $cleanup.RegistryBefore -and $cleanup.Party -eq $cleanup.PartyBefore -and $cleanup.Counter -eq $cleanup.CounterBefore) 'Native disposable fighter cleanup unverified'
[ordered]@{Status='PASS';Core=$Core;Pilot=$Pilot;Encounter=$id;HostPID=$h.PID;JoinPID=$j.PID;NativeLearnerBeforePID=$old.PID;DonorActor=$j.Battle.DonorSkill.NativeCharacter;NativeDonorSkill=$owned;HostLearnedIds=@($h.Battle.DonorSkill.Skills.Id);Target=20047;Receipt=$hit;Damage=$damage.details;Snapshots=$snap;Result='Win';PostBattleMaps=@($a.Native.Map,$z.Native.Map);JoinButton=$choice;Cleanup=$cleanup;Stages=$i}|ConvertTo-Json -Depth 8|Set-Content -Encoding UTF8 "$OutputDirectory/battle102-verified-$short.json"
Write-Host "PASS Join-owned 40202/1, native cost $($hit.NativeEpCost), enemy HP $($hit.HPBefore) to $($hit.HPAfter), $snap matched snapshots and Win"
