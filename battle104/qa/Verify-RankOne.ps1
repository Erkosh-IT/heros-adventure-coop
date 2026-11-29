param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][string]$Core,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$b=Join-Path (Resolve-Path $Run) 'results'
function Json($file){Get-Content $file -Encoding UTF8 -Raw|ConvertFrom-Json}
function Read($tag,$role){Json "$b/npc99-$tag-$role/readback.json"}
function Need($value,$why){if(!$value){throw $why}}
function Canon($v){ConvertTo-Json -InputObject $v -Compress -Depth 8}
$i=Json "$b/battle104-rank-one.json"
Need ($i.Status -ceq 'CAPTURED' -and $i.Pilot -ceq $Pilot -and $i.Core -ceq $Core) 'Incomplete rank-one candidate capture'
$evidence=Json "$b/battle104-verdict.json"
Need ($evidence.Status -ceq 'PASS' -and $evidence.Pilot -ceq $Pilot -and $evidence.Index.Post -ceq $i.PrimaryPost) 'Missing separate rank-two result'
$check=Json "$b/rank-one-$($i.Seed)/restored.json"
Need ($check.Pilot -ceq $Pilot -and $check.Post -ceq $i.PrimaryPost) 'Seed transition was not captured'
$original=Json "$b/npc99-$($i.PrimaryPost)-Join/slot.json"
Need ($original.Count -eq 16) 'Missing original rank-two checkpoint'
foreach($f in $original){Need ((Get-FileHash "$b/rank-one-$($i.Seed)/rank-two-Save0/$($f.File)").Hash -ceq $f.SHA256) 'Secondary test changed the preserved rank-two slot'}
$s=Read $i.Source Join;$learn=Read $i.Learn Join;$j=Read $i.Before Join;$h=Read $i.Trial Host;$joined=Read $i.Attached Join
$volunteer=Read $i.Volunteer Join;$d=$volunteer.Battle.DonorSkill
Need ($volunteer.PID -eq $j.PID -and $d.NativeCharacter -eq $j.Battle.DonorSkill.NativeCharacter) 'Different volunteer or process'
Need ($s.PID -eq $learn.PID -and $learn.PID -eq $j.PID -and $j.PID -eq $joined.PID -and $s.PID -ne $evidence.Roles.Join.ReloadPID -and
      $h.PID -ne $evidence.Roles.Host.ReloadPID -and $j.PID -ne $h.PID -and $s.Native.Map -eq 1301 -and $j.Native.Map -eq 20507 -and $j.Native.Control -and
      $h.Candidate -ceq $Core -and $j.Candidate -ceq $Core -and $h.Battle.ExternalPilot -and $j.Battle.ExternalPilot -and
      @($s.Battle.DonorSkill.Skills).Count -eq 1 -and $learn.Battle.DonorSkill.Invoked -and
      $h.Campaign -ceq $j.Campaign -and $d.NativeCharacter -eq $learn.Battle.DonorSkill.NativeCharacter) 'Unexpected native profiles, candidate or acquisition'
$t=$h.Battle.LastTrial|ConvertFrom-Json
$p=$t.Projection
Need ($t.Status -ceq 'ATTACHED_BOUNDED_MATCH' -and $t.LocalActorId -eq -1 -and !$t.isAI -and $t.ProjectedSkill -eq 40202 -and $t.ProjectedSkillLevel -eq 1 -and
      $p.Skills.Count -eq 2 -and $d.Skills.Count -eq 2 -and $p.CurrentHP -eq $d.CurHp -and $p.MaxHP -eq $d.MaxHP -and
      $p.CurrentEP -eq $d.CurEp -and $p.MaxEP -eq $d.MaxEP -and (Canon $p.Effective) -ceq (Canon $d.Effective) -and
      (Canon $p.Effective) -cne (Canon $evidence.Projection.Effective)) 'First and second native projections are not independently proven'
foreach($id in 40201,40202){
    $native=@($d.Skills|Where-Object Id -eq $id);$fighter=@($p.Skills|Where-Object Id -eq $id)
    Need ($native.Count -eq 1 -and $fighter.Count -eq 1 -and $native[0].Level -eq 1 -and $fighter[0].Rank -eq 1 -and
      $native[0].Owner -eq $d.NativeCharacter -and $fighter[0].Owner -eq $t.ProjectedOwnerPointer -and
      $native[0].Instance -gt 0 -and $fighter[0].Instance -gt 0 -and $fighter[0].Cost -eq $native[0].EpCost) "Ownership or cost differs for $id"
}
Need ($d.Gear.'4063' -eq 10001 -and $d.Gear.'4096' -eq 12005 -and @($d.Gear.psobject.Properties).Count -eq 2 -and
      @($d.GearModifiers.psobject.Properties).Count -eq $p.GearModifiers.Count) 'Equipment proof differs'
foreach($v in $d.GearModifiers.psobject.Properties){
    Need (@($p.GearModifiers|Where-Object {$_.Name -ceq $v.Name -and $_.ScaledBy10000 -eq $v.Value}).Count -eq 1) "Missing gear modifier $($v.Name)"
}
$g=$h.Battle.ActionGate|ConvertFrom-Json
$remote=$joined.Battle.RemoteState|ConvertFrom-Json
Need ($g.DonorProof -ceq "$($t.DonorDescriptor);40201/1,40202/1;$($t.Matched)" -and
   $g.DonorProof -ceq ($volunteer.Battle.ActionGate|ConvertFrom-Json).DonorProof -and
   @($remote.actors|Where-Object {$_[0] -eq -1 -and $_[6] -eq $d.CurHp -and $_[8] -eq $d.CurEp}).Count -eq 1) 'Binding or Join remote fighter differs'
[ordered]@{Status='PASS';Pilot=$Pilot;Core=$Core;Control='native attachment';HostPID=$h.PID;JoinPID=$j.PID;Encounter=$g.Encounter;Donor=$d;Projection=$p;Stages=$i}|ConvertTo-Json -Depth 9|Set-Content "$OutputDirectory/rank-one-projection.json" -Encoding UTF8
Write-Host 'PASS separate rank-one donor and live Host projection on the same candidate'
