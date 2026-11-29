param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$b=Join-Path (Resolve-Path $Run) results
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
function ReadJson($file){Get-Content -Encoding UTF8 -LiteralPath $file -Raw|ConvertFrom-Json}
function Need($ok,$message){if(!$ok){throw $message}}
$prior=ReadJson "$b/battle102-6D848919-skill.json"
$fixed=ReadJson "$b/battle102-C14ED503-skill.json"
$failed=ReadJson "$b/npc99-$($prior.Trial)-Host/readback.json"
$passed=ReadJson "$b/npc99-$($fixed.Trial)-Host/readback.json"
$held=$failed.Battle.LastTrial|ConvertFrom-Json
$gate=$failed.Battle.ActionGate|ConvertFrom-Json
$attached=$passed.Battle.LastTrial|ConvertFrom-Json
$currentGate=$passed.Battle.ActionGate|ConvertFrom-Json
$proof=$currentGate.DonorProof.Split(';')
Need ($prior.Core -ceq $fixed.Core -and $prior.Pilot -cne $fixed.Pilot -and $prior.Status -ceq 'FAIL' -and $fixed.Status -ceq 'CAPTURED') 'Unexpected candidate pair'
Need ($failed.PID -eq $prior.HostPID -and $passed.PID -eq $fixed.HostPID -and $failed.Campaign -ceq $passed.Campaign -and $failed.Candidate -ceq $fixed.Core -and $passed.Candidate -ceq $fixed.Core) 'Wrong native capture identities'
Need ($held.Status -ceq 'HELD_LEARNED_FOUNDATION' -and $held.Foundation -ceq '' -and $gate.Bound -eq 0 -and $gate.NativeRequests -eq 0) 'Expected earlier native hold with no bound recipient or gameplay request'
Need ($attached.Status -ceq 'ATTACHED_BOUNDED_MATCH' -and $attached.ProjectedSkill -eq 40202 -and $attached.ProjectedSkillLevel -eq 1 -and $attached.LocalActorId -eq -1 -and $currentGate.Bound -gt 0) 'Expected verified learned fighter attachment'
Need ($proof.Length -eq 3 -and $proof[0] -ceq $attached.DonorDescriptor -and $proof[1] -ceq '40202/1' -and $proof[2] -ceq $held.Donor -and $proof[2] -ceq $attached.Matched -and $gate.DonorProof -ceq $currentGate.DonorProof) 'Held and accepted trials lack identical authenticated donors'
$seed=ReadJson "$b/npc99-002-Join/readback.json"
$starter=($seed.Battle.Personal|ConvertFrom-Json).Starter
Need ($starter -clike 'S2.*' -and $seed.Campaign -ceq $passed.Campaign) 'Missing pre-learning native donor checkpoint'
$dll="$mod/build/battle-0.10.2-c14ed503/HerosAdventureCoop.BattlePilot.dll"
Need ((Get-FileHash -LiteralPath $dll).Hash -ceq $fixed.Pilot) 'Archived DLL differs from recorded candidate'
$tests=@(& dotnet run --project "$PSScriptRoot/Foundation102/Foundation102.csproj" -c Release -- $dll $proof[2] $starter)
if($LASTEXITCODE -ne 0){throw "Managed validator test failed: $tests"}
$checks=@($tests|Where-Object {$_ -clike 'PASS *'})
Need ($checks.Count -eq 6) 'Incomplete foundation controls'
[ordered]@{Status='PASS';Core=$fixed.Core;Pilot=$fixed.Pilot;PriorPilot=$prior.Pilot;PriorTrial=$prior.Trial;Trial=$fixed.Trial;PriorHost=$failed.PID;Host=$passed.PID;PriorStatus=$held.Status;PriorNativeRequests=$gate.NativeRequests;CurrentStatus=$attached.Status;Controls=$checks} |
    ConvertTo-Json -Depth 3|Set-Content -LiteralPath $OutputFile -Encoding UTF8
"PASS native foundation hold and subsequent attachment, exact committed validator and five negative controls"
