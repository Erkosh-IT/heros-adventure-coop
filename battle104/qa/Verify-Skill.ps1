param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][string]$Core,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
function Json($path){Get-Content -LiteralPath $path -Encoding UTF8 -Raw|ConvertFrom-Json}
function Read($tag,$role){Json "$b/npc99-$tag-$role/readback.json"}
function Check($ok,$errorText){if(!$ok){throw $errorText}}
function Canon($value){ConvertTo-Json -InputObject $value -Depth 10 -Compress}
function Owned($d){@($d.Skills|Sort-Object Id|ForEach-Object{"$($_.Id)/$($_.Level)/$($_.EpCost)"}) -join ','}
function Slot($tag,$role){
 $members=Json "$b/npc99-$tag-$role/slot.json"
 $members|Sort-Object File
}
$index=Json "$b/battle104-$($Pilot.Substring(0,8))-skill.json"
$report=[ordered]@{Status='FAIL';Pilot=$Pilot;Core=$Core;Index=$index;Roles=@{}}
try{
 [xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
 Check ($wsb.Configuration.Networking -ceq 'Disable' -and $wsb.Configuration.ClipboardRedirection -ceq 'Disable') 'Lab isolation'
 $i=$index
 Check ($i.Pilot -ceq $Pilot -and $i.Core -ceq $Core -and $i.Status -ceq 'CAPTURED' -and $i.Post -and $i.HostPID -ne $i.JoinPID) 'Incomplete paired candidate capture'
 $enc=[guid]$i.Encounter;$short=$enc.ToString('N')
 $j=Read $i.Before Join;$h=Read $i.Before Host
 $volunteer=Read $i.Volunteer Join
 $d=$volunteer.Battle.DonorSkill
 Check ($volunteer.PID -eq $j.PID -and $volunteer.Role -ceq 'Join' -and $d.NativeCharacter -eq $j.Battle.DonorSkill.NativeCharacter) 'Unbound native volunteer sample'
 Check ((@($d.Skills.Id|Sort-Object) -join ',') -ceq '40201,40202' -and (@($h.Battle.DonorSkill.Skills.Id) -join ',') -ceq '40201') 'Independent native donors'
 $raw=Read ((Get-Content "$r/donor-before-tag.txt" -Raw).Trim()) Join
 $learn=Read ((Get-Content "$r/donor-after-tag.txt" -Raw).Trim()) Join
 $learned=$learn.Battle.DonorSkill
 Check ($raw.PID -eq $learn.PID -and $learn.PID -ne $j.PID -and $learned.Invoked -and !$d.Invoked -and
   (@($raw.Battle.DonorSkill.Skills.Id) -join ',') -ceq '40201' -and
   (@($d.Skills|Sort-Object Id|ForEach-Object {"$($_.Id)/$($_.Level)"}) -join ',') -ceq '40201/1,40202/2' -and
   (Owned $learned) -ceq (Owned $d) -and $learned.InstanceId -eq $d.InstanceId -and
   $d.Effective[2] -eq $learned.Effective[2] -and $d.Effective[5] -eq $learned.Effective[5] -and
   $d.Effective[2] -ne $h.Battle.DonorSkill.Effective[2] -and (Canon $d.Gear) -ceq (Canon $learned.Gear) -and
   (Canon $d.GearModifiers) -ceq (Canon $learned.GearModifiers)) 'Second native build was not learned, saved and reloaded'
 $oldJoin=Json "$PSScriptRoot/../../build/thelastgame-dual-c8a2b78123/results/npc99-014-Join/readback.json"
 Check ($oldJoin.Battle.DonorSkill.Skills[1].Id -eq 40202 -and $oldJoin.Battle.DonorSkill.Skills[1].Level -eq 1 -and
   (Canon $d.Effective) -cne (Canon $oldJoin.Battle.DonorSkill.Effective)) 'Expected distinct native skill rank and effective attributes versus prior build'
 $report.Fixture=[ordered]@{Role='Join';SeedPID=$learn.PID;BattlePID=$j.PID;OldSkills=(Owned $raw.Battle.DonorSkill);Learned=(Owned $learned);PreviousRankOne=$oldJoin.Battle.DonorSkill;Before=$raw.Battle.DonorSkill}
 $sum=@{}
 foreach($s in $d.Skills){
   Check ($s.HasCharacterPropAdd -and $s.LevelName -and $s.CharacterPropAdd.Count -gt 0) 'Native level template missing'
   foreach($prop in $s.CharacterPropAdd){
     Check ($prop.key -and $prop.Integers.Count -eq 1 -and $prop.Decimals.Count -eq 1 -and
       $prop.Integers[0] -eq $prop.Decimals[0]) 'Unsupported native martial modifier shape'
     $sum[$prop.key]+=[decimal]$prop.Decimals[0]
   }
 }
 $actual=($volunteer.Battle.Personal|ConvertFrom-Json).Properties.Kungfu
 Check (@($actual.psobject.Properties).Count -eq $sum.Count) 'Native character martial key set differs from own level templates'
 foreach($key in $sum.Keys){
   $bits=$actual.psobject.Properties[$key].Value
   Check ($bits.Count -eq 4 -and [decimal]::new([int[]]$bits) -eq $sum[$key]) "Native character martial component differs at $key"
 }
 $report.RankedContributions=$sum
 $trial=(Read $i.Trial Host).Battle.LastTrial|ConvertFrom-Json
 $proof=($volunteer.Battle.ActionGate|ConvertFrom-Json).DonorProof
 Check ($proof -ceq "$($trial.DonorDescriptor);40201/1,40202/2;$($trial.Matched)") 'Native projection differs from this volunteer receipt'
 $p=$trial.Projection
 Check ($trial.Status -ceq 'ATTACHED_BOUNDED_MATCH' -and $trial.LocalActorId -eq -1 -and !$trial.isAI -and $p.Skills.Count -eq 2 -and $p.CurrentHP -eq $d.CurHp -and $p.MaxHP -eq $d.MaxHP -and $p.CurrentEP -eq $d.CurEp -and $p.MaxEP -eq $d.MaxEP -and (Canon $p.Effective) -ceq (Canon $d.Effective)) 'Native projected fighter stats'
 foreach($s in $d.Skills){
  $k=@($p.Skills|Where-Object Id -eq $s.Id)
  Check ($k.Count -eq 1 -and $k[0].Owner -eq $trial.ProjectedOwnerPointer -and $k[0].Instance -gt 0 -and $s.Owner -eq $d.NativeCharacter -and $s.Level -eq $k[0].Rank -and $s.EpCost -eq $k[0].Cost) "Ownership, rank or cost for $($s.Id)"
 }
 $mods=@($d.GearModifiers.psobject.Properties)
 Check ($mods.Count -eq @($p.GearModifiers).Count) 'Equipment modifier count'
 foreach($v in $mods){Check (@($p.GearModifiers|Where-Object {$_.Name -ceq $v.Name -and $_.ScaledBy10000 -eq $v.Value}).Count -eq 1) "Equipment modifier $($v.Name)"}
 $a=Read $i.After Host;$z=Read $i.After Join
 $g=$a.Battle.ActionGate|ConvertFrom-Json
 $history=@($g.History|Where-Object {[guid]$_.Encounter -eq $enc})
 Check (@($history|Group-Object Ticket|Where-Object Count -ne 1).Count -eq 0) 'Duplicate committed ticket'
 $hits=@($history|Where-Object {$_.Actor -eq -1 -and $_.Choice -like 'attack:*'})
 Check ($hits.Count -ge 2 -and $hits[0].Skill -eq 40201 -and $hits[1].Skill -eq 40202 -and $hits[0].Activation -lt $hits[1].Activation) 'Two distinct ordered native activations'
 $rows=@(Get-Content "$b/npc99-$($i.After)-Host/battle100.ndjson" -Encoding UTF8|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $a.PID -and $_.encounter -and [guid]$_.encounter -eq $enc})
 $native=@($rows|Where-Object kind -ceq 'state'|ForEach-Object details)
 $snapshots=@();$revision=0
 foreach($line in Get-Content "$b/npc99-$($i.After)-Join/BepInEx.log" -Encoding UTF8){
  if($line -cmatch "BATTLE100 REMOTE encounter=$short revision=(\d+) native=(.+)$"){
   $seq=[long]$Matches[1];$raw=$Matches[2];Check ($seq -gt $revision) 'Stale remote revision';$revision=$seq
  }elseif($line -cmatch "BATTLE100 CLOSED encounter=$short native=(.+)$"){$raw=$Matches[1]}else{continue}
  Check ($raw -cin $native) 'Snapshot mismatch';$snapshots+=($raw|ConvertFrom-Json)
 }
 $damage=@($rows|Where-Object {$_.kind -ceq 'damage' -and $_.details.actor -eq -1 -and $_.details.target -eq $i.Target})
 $total=0
 foreach($hit in $hits){
  $k=$p.Skills|Where-Object Id -eq $hit.Skill
  Check ($hit.Target -eq $i.Target -and $hit.Choice -ceq "attack:$($i.Target):$($k.Id)" -and $hit.SkillLevel -eq $k.Rank -and $hit.NativeEpCost -eq $k.Cost -and $hit.EPBefore-$hit.EPAfter -eq $k.Cost -and $hit.CastSkillOwner -eq $k.Owner -and $hit.CastSkillPointer -eq $k.Instance -and $hit.Event -gt 0 -and $hit.HPBefore -gt $hit.HPAfter -and $hit.DamageEvents -gt 0) "Native cast readback for $($hit.Skill)"
  $total+=$hit.HPBefore-$hit.HPAfter
  $seen=$false
  foreach($st in $snapshots){
   $fighter=$enemy=$null
   foreach($actor in $st.actors){if($actor[0] -eq -1){$fighter=$actor};if($actor[0] -eq $i.Target){$enemy=$actor}}
   if($fighter -and $enemy -and $fighter[8] -eq $hit.EPAfter -and $enemy[6] -eq $hit.HPAfter){$seen=$true;break}
  }
  Check $seen "No matching Join HP/EP snapshot for $($hit.Skill)"
  $screen=@(Get-ChildItem "$b/npc99-$($i.After)-Join" -Filter "battle101-gueststrike-$($j.PID)-*.json"|Where-Object {
   $v=Json $_.FullName;$v.Stage -ceq 'action' -and $v.Choice -ceq $hit.Choice -and ($v.Gate|ConvertFrom-Json).Ticket -ceq $hit.Ticket -and [guid]$v.Encounter -eq $enc -and $v.Panel.Visible -and (Test-Path ([IO.Path]::ChangeExtension($_.FullName,'png')))
  })
  Check ($screen.Count -eq 1) "No unique Join selection screenshot for $($hit.Skill)"
 }
 Check (($damage|ForEach-Object {$_.details.amount}|Measure-Object -Sum).Sum -eq $total -and @($rows|Where-Object {$_.kind -ceq 'battle-complete' -and $_.details -ceq 'Win'}).Count -eq 1 -and @($snapshots|Where-Object outcome -ceq 'Win').Count -gt 0) 'Independent damage or shared victory'
 $report.Projection=$p;$report.Donor=$d;$report.Hits=$hits;$report.Snapshots=$snapshots.Count
 foreach($role in 'Host','Join'){
  $before=Read $i.Before $role;$after=Read $i.After $role;$save=Read $i.Save $role;$fresh=Read $i.Post $role
  $inst=Json "$b/battle100-$role-$($Pilot.Substring(0,12))-installed.json"
  Check ($inst.Pilot -ceq $Pilot -and $inst.Candidate -ceq $Core -and $before.PID -eq $i.($role+'PID') -and $after.PID -eq $before.PID -and $save.PID -eq $before.PID -and $fresh.PID -ne $before.PID -and $before.Native.Map -eq 20507 -and $after.Native.Map -eq 20507 -and $fresh.Native.Map -eq 20310) "$role native processes/maps"
  foreach($v in $before,$after,$save,$fresh){
   $c=$v.Battle.DonorSkill
   Check ($v.Candidate -ceq $Core -and $v.Role -ceq $role -and $v.Campaign -ceq $before.Campaign -and $v.Battle.ExternalPilot -and $v.Native.Control -and $v.Native.Roaming -and (Owned $c) -ceq (Owned $before.Battle.DonorSkill) -and $v.Native.Pills -eq $before.Native.Pills -and (Canon $v.Battle.Bag) -ceq (Canon $before.Battle.Bag) -and !$v.Battle.RegistryWitness.BoundFighterPresent) "$role character, inventory or roaming"
   foreach($key in 'TagDigest','FactionDigest','RelationDigest','Loyalty'){Check ($v.Personal.$key -ceq $before.Personal.$key) "$role changed $key"}
  }
  foreach($key in 'CurHp','CurEp','Effective','Gear','GearModifiers'){Check ((Canon $save.Battle.DonorSkill.$key) -ceq (Canon $fresh.Battle.DonorSkill.$key)) "$role save/reload $key"}
  $old=@(Slot $i.PreSave $role);$saved=@(Slot $i.Saved $role);$disk=@(Slot $i.Post $role)
  Check ($old.Count -eq 16 -and $saved.Count -eq 16 -and $disk.Count -eq 16 -and (Compare-Object $old $saved -Property File,SHA256) -and !(Compare-Object $saved $disk -Property File,SHA256,Bytes) -and $save.Personal.GraphDigest -ceq $fresh.Personal.GraphDigest) "$role fresh native checkpoint"
  Check ($before.Personal.GraphEntries.Count -eq $before.Personal.GraphRows -and $after.Personal.GraphEntries.Count -eq $after.Personal.GraphRows -and $before.Personal.GraphRows -gt 0) "$role graph fields absent"
  $report.Roles[$role]=[ordered]@{Before=$before.Battle.DonorSkill;After=$after.Battle.DonorSkill;Saved=$save.Battle.DonorSkill;Reload=$fresh.Battle.DonorSkill;SavedPID=$save.PID;ReloadPID=$fresh.PID;Inventory=$fresh.Battle.Bag;GraphDelta=@(Compare-Object $before.Personal.GraphEntries $after.Personal.GraphEntries);SavedGraph=$save.Personal.GraphDigest;ReloadGraph=$fresh.Personal.GraphDigest;SlotMembers=$disk.Count}
 }
 $report.Status='PASS'
}catch{$report.Error=$_.Exception.Message;throw}
finally{$report|ConvertTo-Json -Depth 10|Set-Content "$OutputDirectory/battle104-verdict.json" -Encoding UTF8}
