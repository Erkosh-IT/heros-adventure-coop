param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$runPath=(Resolve-Path -LiteralPath $Run).Path
$results=Join-Path $runPath 'results'
$pilot='C14ED5030C1D2016F8915BE297389C4E9E15D18A9857FE52EEC148217311969F'
function ReadJson($file){Get-Content -LiteralPath $file -Raw -Encoding UTF8|ConvertFrom-Json}
function Check($condition,$description){if(!$condition){throw $description}}
function ReadTag($name){(Get-Content -LiteralPath "$runPath/$name.txt" -Raw).Trim()}
function ReadStage($tag,$role,$file){ReadJson "$results/npc99-$tag-$role/$file.json"}
function Slot($tag,$role){
 $manifest=ReadStage $tag $role 'slot'
 $files=@($manifest|Sort-Object File)
 Check ($files.Count -eq 16 -and @($files.File|Sort-Object -Unique).Count -eq 16) "$role stage $tag incomplete slot"
 foreach($f in $files){Check ($f.File -like '*.save' -and $f.SHA256 -cmatch '^[0-9A-F]{64}$' -and $f.Bytes -gt 0) "$role stage $tag invalid member"}
 $files
}
function Skills($donor){(@($donor.Skills|Sort-Object Id|ForEach-Object {"$($_.Id)/$($_.Level)"}) -join ',')}
$report=[ordered]@{Status='FAIL';Pilot=$pilot;Roles=[ordered]@{};Limitations=@('No post-victory native save or subsequent reload was performed.','Graph digests changed independently after combat. Captured hashes cannot attribute each change to a native event.','Inventory evidence covers Revival Pills. Personal EP and combat-fighter EP are distinct native values.')}
try{
 $index=ReadJson "$results/battle102-C14ED503-skill.json"
 $cast=ReadJson "$results/battle102-verified-$(([guid]$index.Encounter).ToString('N')).json"
 Check ($index.Pilot -ceq $pilot -and $cast.Pilot -ceq $pilot -and $cast.Status -ceq 'PASS' -and $cast.Encounter -eq $index.Encounter) 'Missing verified candidate encounter'
 $shop=ReadTag 'fixture-shop';$saved=ReadTag 'fixture-saved'
 $report.Stages=[ordered]@{PreSave=$shop;Saved=$saved;Reload=$index.Seed;After=$index.After}
 foreach($role in 'Host','Join'){
  $previous=ReadStage $saved $role 'readback';$fresh=ReadStage $index.Seed $role 'readback';$after=ReadStage $index.After $role 'readback'
  $oldSlot=@(Slot $shop $role);$savedSlot=@(Slot $saved $role);$freshSlot=@(Slot $index.Seed $role);$afterSlot=@(Slot $index.After $role)
  Check (!(Compare-Object $oldSlot $savedSlot -Property File)) "$role save member names changed"
  $changed=@(Compare-Object $oldSlot $savedSlot -Property File,SHA256|Where-Object SideIndicator -eq '=>').Count
  Check ($changed -gt 0 -and !(Compare-Object $savedSlot $freshSlot -Property File,Bytes,SHA256) -and !(Compare-Object $savedSlot $afterSlot -Property File,Bytes,SHA256)) "$role slot write or integrity failed"
  Check ($previous.PID -ne $fresh.PID -and $fresh.PID -eq $index.($role+'PID') -and $fresh.PID -eq $after.PID -and $fresh.Candidate -ceq $index.Core -and $after.Candidate -ceq $index.Core) "$role process mismatch"
  $expectedSkills=if($role -ceq 'Host'){'40201/1'}else{'40201/1,40202/1'}
  $pills=if($role -ceq 'Host'){2}else{0}
  foreach($s in $previous,$fresh,$after){
   $d=$s.Battle.DonorSkill
   Check ($s.Role -ceq $role -and $s.Campaign -ceq $fresh.Campaign -and $s.Native.Map -eq 20310 -and $s.Native.Control -and $s.Native.Roaming -and $s.Native.Pills -eq $pills -and $d.InstanceId -eq 100401 -and $d.Level -eq 1 -and $d.CurEp -eq 590 -and (Skills $d) -ceq $expectedSkills) "$role personal native state mismatch"
  }
  foreach($s in $fresh,$after){foreach($skill in $s.Battle.DonorSkill.Skills){Check ($skill.Owner -eq $s.Battle.DonorSkill.NativeCharacter -and $skill.Instance -gt 0 -and !$s.Battle.DonorSkill.Invoked) "$role fresh native owner mismatch"}}
  foreach($key in 'TagDigest','GraphDigest','FactionDigest','RelationDigest'){
   Check ($previous.Personal.$key -cmatch '^[0-9A-F]{64}$' -and $previous.Personal.$key -ceq $fresh.Personal.$key) "$role $key failed to round-trip"
   if($key -ne 'GraphDigest'){Check ($fresh.Personal.$key -ceq $after.Personal.$key) "$role $key changed across battle"}
  }
  Check ($previous.Personal.Loyalty -eq $fresh.Personal.Loyalty -and $fresh.Personal.Loyalty -eq $after.Personal.Loyalty) "$role loyalty drift"
  $report.Roles[$role]=[ordered]@{PriorPID=$previous.PID;FreshPID=$fresh.PID;SaveMembers=16;RewrittenMembers=$changed;SavedReloadedAndUnmodifiedAcrossBattle=$true;NativeSkills=$expectedSkills;PersonalEP=$after.Battle.DonorSkill.CurEp;PersonalPills=$pills;FreshGraph=$fresh.Personal.GraphDigest;AfterGraph=$after.Personal.GraphDigest;GraphRowsBefore=$fresh.Personal.GraphRows;GraphRowsAfter=$after.Personal.GraphRows}
 }
 $report.Status='PASS';$report.Encounter=$index.Encounter
}catch{$report.Error=$_.Exception.Message;throw}finally{$report|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $OutputFile -Encoding UTF8}
Write-Host 'PASS both independent native Save0 reloads, known personal skills, EP, pills and protected progression fields'
