param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CombatIndex)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$m=(Resolve-Path "$PSScriptRoot/../..").Path
$idx=Get-Content $CombatIndex -Raw|ConvertFrom-Json;$close=Get-Content "$b/battle101-release-close.json" -Raw|ConvertFrom-Json
$out="$b/battle101-physician-idle.json"
if($close.Pilot -cne $idx.Pilot -or $idx.Map -ne 20507 -or (Test-Path $out) -or (Test-Path "$b/done.txt")){throw 'A completed final-pin Release and fresh idle comparison are required'}
function Step($line){& "$PSScriptRoot/Send101.ps1" -Run $r -Lines $line -Wait}
function Read($tag){Get-Content "$b/npc99-$tag-Join/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
$e=[ordered]@{Status='RUNNING';Scope='One fresh Join roaming, no Host/no battle, final-pin observer';Pilot=$idx.Pilot;Core=$idx.Core;Samples=@()}
function Save{$e|ConvertTo-Json -Depth 8|Set-Content $out -Encoding UTF8}
function Check($q,$msg){if(!$q){throw $msg}}
function Snap($tag){
 $v=Read $tag
 Check ($v.PID -eq $e.PID -and $v.Candidate -ceq $idx.Core -and $v.Native.Map -eq 20507 -and $v.Native.Control -and $v.Native.Roaming -and !$v.Native.Story -and !$v.Native.Dialogue -and !$v.Battle.Ready -and !$v.Battle.Driver.Armed -and !$v.Battle.HostState -and !$v.Battle.RemoteState -and $v.Native.TimeScale -eq 1 -and @($v.Battle.RegistryWitness.PartyIds).Count -eq 1 -and !$v.Battle.RegistryWitness.BoundFighterPresent) 'Unexpected automatic control, peer or gameplay mutation'
 $e.Samples+=@{Tag=$tag;UTC=(Get-Item "$b/npc99-$tag-Join/readback.json").LastWriteTimeUtc.ToString('o');Registry=$v.Battle.Registry;RegistryWitness=$v.Battle.RegistryWitness;Graphs=$v.Personal.GraphDigest;Tags=$v.Personal.TagDigest;RoleGrid=$v.Native.Grid;TimeScale=$v.Native.TimeScale;Frame=$v.Native.Frame}
 Save
}
try{
 Save
 $e.Checkpoint=Step 'Host npc99 restorej'
 $e.Title=Step 'Join restart,Join npc99 loadj'
 $e.Seed=Step 'Join npc99 observe';$v=Read $e.Seed
 Check ($v.Native.Map -eq 1301 -and $v.Native.Control -and !$v.Battle.Ready -and !$v.Battle.RegistryWitness.BoundFighterPresent) 'Fresh solitary Join must start from its native temple checkpoint'
 $e.PID=$v.PID
 $e.Travel=Step 'Join npc99 enter_20507'
 $e.Before=Step 'Join npc99 observe';Snap $e.Before
 $originalTime=(Get-Item "$b/npc99-$($idx.After)-Join/readback.json").LastWriteTimeUtc - (Get-Item "$b/npc99-$($idx.Before)-Join/readback.json").LastWriteTimeUtc
 $e.TargetElapsedSeconds=[Math]::Round($originalTime.TotalSeconds)
 $e.CombatJoinFrames=(Read $idx.After).Native.Frame-(Read $idx.Before).Native.Frame
 $start=[datetime]::UtcNow;$end=$start+$originalTime
 while([datetime]::UtcNow -lt $end){$remaining=($end-[datetime]::UtcNow).TotalSeconds;$ms=[Math]::Max(100,[Math]::Min(45000,[int]($remaining*1000)));Start-Sleep -Milliseconds $ms;$t=Step 'Join npc99 observe';Snap $t}
 $e.After=$e.Samples[-1].Tag
 $earlier=Read $e.Before;$later=Read $e.After
 $e.Delta=$later.Battle.Registry.Count-$earlier.Battle.Registry.Count
 $e.NewResidents=@(Compare-Object $earlier.Personal.FixtureRoster $later.Personal.FixtureRoster -Property Id,Template,Map -PassThru|Where-Object SideIndicator -eq '=>'|Select-Object Id,Template,Name,Map)
 $e.ElapsedSeconds=[Math]::Round(([datetime]::UtcNow-$start).TotalSeconds)
 $e.Status='CAPTURED';Save
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
finally{if($e.Title){$end=Step 'Join close';$e.Closed=$end;Save}}
