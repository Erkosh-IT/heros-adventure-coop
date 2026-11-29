param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Index)
$ErrorActionPreference='Stop'
$b=Join-Path (Resolve-Path $Run) 'results';$e=Get-Content $Index -Encoding UTF8 -Raw|ConvertFrom-Json
function Need($ok,$why){if(!$ok){throw $why}}
function Sample($t,$role){Get-Content "$b/npc99-$t-$role/readback.json" -Raw|ConvertFrom-Json}
function Disk($t,$role){Get-Content "$b/npc99-$t-$role/slot.json" -Raw|ConvertFrom-Json}
Need ($e.Before -and $e.Save -and $e.Saved -and $e.After) 'Missing save or fresh reload'
$output=[ordered]@{Pilot=$e.Pilot;Core=$e.Core;Before=$e.Before;NativeSave=$e.Save;SavedFiles=$e.Saved;Fresh=$e.Fresh;After=$e.After;Roles=@{}}
foreach($role in 'Host','Join'){
 $prior=Sample $e.Before $role;$save=Sample $e.Save $role;$fresh=Sample $e.Fresh $role;$reload=Sample $e.After $role
 Need ($prior.PID -eq $save.PID -and $save.PID -ne $fresh.PID -and $fresh.PID -eq $reload.PID -and $fresh.Role -ceq $role -and $fresh.Candidate -ceq $e.Core -and $fresh.Campaign -ceq $prior.Campaign) "Unbound $role reload"
 $a=Disk $e.Before $role;$s=Disk $e.Saved $role;$z=Disk $e.After $role
 Need ($a.Count -eq 16 -and $s.Count -eq 16 -and $z.Count -eq 16 -and (Compare-Object $a $s -Property File,SHA256) -and !(Compare-Object $s $z -Property File,SHA256)) "Incomplete or modified native $role slot"
 foreach($v in $fresh,$reload){
  Need ($v.Native.Map -eq 20310 -and $v.Native.Control -and $v.Native.Roaming -and !$v.Native.Dialogue -and !$v.Native.Story -and $v.Native.Pills -eq $save.Native.Pills -and $v.Personal.FactionDigest -ceq $save.Personal.FactionDigest) "Native $role save state differs"
  $personal=$save.Battle.Personal|ConvertFrom-Json
  Need ($null -ne $v.Battle.RegistryWitness.BoundFighterPresent -and !$v.Battle.RegistryWitness.BoundFighterPresent -and $v.Battle.Registry.Party -eq $save.Battle.Registry.Party -and @($v.Battle.RegistryWitness.PartyIds).Count -eq 1 -and $v.Battle.RegistryWitness.PartyIds[0] -eq $personal.InstanceId) "Registered or persistent extra $role fighter"
  Need (($v.Battle.Bag|ConvertTo-Json -Compress -Depth 8) -ceq ($save.Battle.Bag|ConvertTo-Json -Compress -Depth 8)) "$role native bag changed"
 }
 $output.Roles[$role]=@{Writer=$save.PID;Reader=$fresh.PID;Members=16;Changed=@(Compare-Object $a $s -Property File,SHA256|Where-Object SideIndicator -eq '=>').Count;Pills=$reload.Native.Pills;Party=$fresh.Battle.RegistryWitness.PartyIds;BoundFighterPresent=$fresh.Battle.RegistryWitness.BoundFighterPresent;
   RegistryBeforeSave=$prior.Battle.Registry;RegistryAtNativeSave=$save.Battle.Registry;RegistryAtFreshLoad=$fresh.Battle.Registry;RegistryAtPairedRead=$reload.Battle.Registry;
   RawCountAndCounterAtLoadMatchWriter=($save.Battle.Registry.Count -eq $fresh.Battle.Registry.Count -and $save.Battle.Registry.Counter -eq $fresh.Battle.Registry.Counter)}
}
$output.Status='PASS'
$output|ConvertTo-Json -Depth 8|Set-Content "$b/battle101-saved-return-witness.json" -Encoding UTF8
'PASS native saved files, fresh distinct games, own party and inventory; temporary native fighter absent on both fresh loads'
