param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Pair,[ValidatePattern('^\d{3}$')][string]$RecoveryPair,[ValidatePattern('^\d{3}$')][string]$FreshBefore,[ValidatePattern('^\d{3}$')][string]$CleanupPair)
$ErrorActionPreference='Stop'
$b=Join-Path (Resolve-Path $Run) 'results'
$duel=Get-Content "$b/battle100-duel-verdict.json" -Raw -Encoding UTF8|ConvertFrom-Json
if(!$duel.NativeReturn.Join){throw 'Join did not retain roaming'}
if(!$duel.NativeReturn.Host){
 if(!$RecoveryPair -or $duel.NativeOutcome -cnotcontains 'Lose'){throw 'Host needs recorded native Continue after its defeat'}
 $continued=Get-Content -Raw "$b/npc99-$RecoveryPair-Host/readback.json"|ConvertFrom-Json
 $base=Get-Content -Raw "$b/npc99-$($duel.Before)-Host/readback.json"|ConvertFrom-Json
 if($continued.PID -ne $duel.HostPID -or $continued.Candidate -cne $duel.Candidate -or !$continued.Native.Control -or $continued.Native.Map -ne 1301 -or $continued.Native.Pills -ne $base.Native.Pills){throw 'Native return via Continue was not demonstrated'}
 $oldSlot=Get-Content -Raw "$b/npc99-$($duel.Before)-Host/slot.json"|ConvertFrom-Json
 $newSlot=Get-Content -Raw "$b/npc99-$RecoveryPair-Host/slot.json"|ConvertFrom-Json
 if($oldSlot.Count -ne 16 -or $newSlot.Count -ne 16 -or (Compare-Object $oldSlot $newSlot -Property File,SHA256,Bytes)){throw 'Save0 changed across defeat and reload'}
}
if([bool]$FreshBefore -ne [bool]$CleanupPair){throw 'Fresh-process gameplay requires the cleanup from the original battle process'}
$proof=[ordered]@{FreshRoamingTrial=$FreshBefore;CleanupStage=$CleanupPair;Candidate=$duel.Candidate;Tag=$Pair;HostContinue=$RecoveryPair;Cleanup=$null;Greetings=@{};Movement=@()}
foreach($role in 'Host','Join'){
 $pre=if($FreshBefore){$FreshBefore}else{$duel.Final};$old="$b/npc99-$pre-$role";$dir="$b/npc99-$Pair-$role"
 $v=Get-Content "$dir/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
 $pidKey=$role+'PID'
 $previous=Get-Content "$old/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
 if($previous.Candidate -cne $duel.Candidate -or $previous.Campaign -cne $duel.Campaign -or $previous.Role -cne $role -or $previous.PID -ne $v.PID -or (!$FreshBefore -and $v.PID -ne $duel.$pidKey)){throw 'Roaming regression and captured process identities disagree'}
 if($v.Role -cne $role -or $v.Candidate -cne $duel.Candidate -or $v.Native.Map -ne 20310 -or
 !$v.Native.Greeting -or $v.Native.Target.Id -ne 20047 -or !@($v.Native.Words|Where-Object {$_}).Count){throw "Missing native shop greeting for $role"}
 $proof.Greetings[$role]=@{PID=$v.PID;Target=$v.Native.Target;Grid=$v.Native.Grid;Words=$v.Native.Words}
 if($role -eq 'Host'){
  $from=if($CleanupPair){Get-Content -Raw "$b/npc99-$CleanupPair-Host/readback.json"|ConvertFrom-Json}else{$v}
  if($from.PID -ne $duel.HostPID -or $from.Role -cne 'Host' -or $from.Candidate -cne $duel.Candidate){throw 'Cleanup must come from the actual native battle process'}
  $cleanup=$from.Battle.LastTrial|ConvertFrom-Json
  if($null -eq $cleanup.Registered -or $cleanup.Registered -or $cleanup.PartyBefore -le 0 -or $cleanup.RegistryBefore -le 0 -or
    $cleanup.CounterBefore -le 0 -or $cleanup.Party -ne $cleanup.PartyBefore -or $cleanup.Counter -ne $cleanup.CounterBefore -or
    $cleanup.Registry -ne $cleanup.RegistryBefore){throw 'Missing native actor cleanup evidence'}
  $proof.Cleanup=$cleanup
 }
 $prior=@(Get-Content "$old/BepInEx.log" -Encoding UTF8)
 $log=@(Get-Content "$dir/BepInEx.log" -Encoding UTF8)
 if($log.Count -lt $prior.Count -or $log[$prior.Count-1] -cne $prior[-1]){throw 'Expected append-only process log'}
 $walk=$null
 foreach($line in $log|Select-Object -Skip $prior.Count){
  if($line -match 'CHARACTER POSE gen=(\d+) map=20310 pose=walk '){$walk=$matches[1]}
  if($null -ne $walk -and $line -match "CHARACTER POSE gen=$walk map=20310 pose=idle "){$proof.Movement+=@{SeenOn=$role;Generation=$walk};break}
 }
}
if(!$proof.Movement){throw 'No same-generation remote walk-to-idle after battle return'}
$proof.Status='PASS'
$proof|ConvertTo-Json -Depth 8|Set-Content "$b/battle100-postbattle-verdict.json" -Encoding UTF8
