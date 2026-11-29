param([Parameter(Mandatory)][string]$Run,[ValidatePattern('^\d{3}$')][string]$ClosedDialogue)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results"
$e=[ordered]@{Status='RUNNING'}
. "$PSScriptRoot/SharedWin.ps1"
function Save{$e|ConvertTo-Json -Depth 7|Set-Content "$b/ui-battle.json" -Encoding UTF8}
function Step($s){& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $s -Wait}
function Read($t,$s){Get-Content "$b/npc99-$t-$s/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
function Require($x,$reason){if(!$x){throw $reason}}
function Until($key,$predicate,$limit=5){
 for($i=0;$i -lt $limit;$i++){
  $t=Step 'Host npc99 pair';$a=Read $t Host;$b2=Read $t Join
  if($a.Battle.Driver.Error -or $b2.Battle.Driver.Error){throw "Battle driver $t $($a.Battle.Driver.Error) $($b2.Battle.Driver.Error)"}
  if(&$predicate $a $b2 $t){$e[$key]=$t;Save;return}
  Start-Sleep -Seconds 3
 }
 throw "$key never observed"
}
try{
 if($ClosedDialogue){
  $old=Get-Content "$b/ui-battle.json" -Raw|ConvertFrom-Json
  foreach($property in $old.psobject.Properties){if($property.Name -notin 'Status','Error'){$e[$property.Name]=$property.Value}}
  $e.CloseChat=$ClosedDialogue;Save
 }else{
 & "$PSScriptRoot/Enable-Resize.ps1" -Run $r
 $e.Small=& "$r/ui-send.ps1" -Run $r -Lines 'Join npc99 ui-small,Join npc99 stashkey,Host npc99 pair' -Wait;Save
 $v=Read $e.Small Join
 $e.ScaleObserved=($v.Native.Width -eq 1024 -and $v.Native.Height -eq 576 -and $v.Battle.JoinPanel.Stash.Visible)
 $close=if($v.Panel.Open){'Join npc99 stashkey,'}else{''}
 $e.Restored=& "$r/ui-send.ps1" -Run $r -Lines ($close+'Join npc99 ui-restore,Host npc99 pair') -Wait;Save
 $e.Roaming=Step 'Host npc99 pair';Save
 $p=Read $e.Roaming Join;$h=Read $e.Roaming Host
 Require ($p.Native.Map -eq 1301 -and $h.Native.Map -eq 1301 -and !$p.Panel.Open -and !$h.Panel.Open) 'Closed compact windows required for native movement'
 $e.Walk=Step 'Join click 850 490,Join wait 5000,Host npc99 pair';Save
 $walk=Read $e.Walk Join
 $e.MovementObserved=(($p.Native.Grid -join ',') -cne ($walk.Native.Grid -join ','))
 $e.Search=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction search
 $e.Personal=Step 'Host npc99 pair';Save
 $current=Read $e.Personal Join;$peer=Read $e.Personal Host
 $e.PersonalLootObserved=($current.Native.Pills -eq $p.Native.Pills+2 -and $peer.Native.Pills -eq $h.Native.Pills -and $peer.Panel.Available -eq $h.Panel.Available -and $current.Panel.Available -eq $h.Panel.Available);Save
 $e.Donor=Step 'Join npc99 learn102';Save
 $e.Shop=Step 'Host npc99 twoshop';Save
 Until ShopReady {param($h,$j) $h.Native.Map -eq 20310 -and $j.Native.Map -eq 20310 -and $h.Native.Control -and $j.Native.Control}
 $e.Chat=Step 'Join npc99 stashkey,Join npc99 talk_20047,Join wait 1100,Host npc99 pair';Save
 $j=Read $e.Chat Join
 Require ($j.Native.Dialogue -and !$j.Battle.JoinPanel.Stash.Visible -and !$j.Battle.JoinPanel.Visible) 'Native grocery dialogue and silent custom controls required'
 $e.ChatShortcut=Step 'Join npc99 stashkey,Host npc99 pair';Save
 $j=Read $e.ChatShortcut Join
 Require ($j.Native.Dialogue -and !$j.Battle.JoinPanel.Stash.Visible) 'Stash shortcut leaked through dialogue capture'
 if($j.Native.Greeting){$e.Greeting=Step 'Join key 32 300,Host wait 800,Host npc99 pair';$j=Read $e.Greeting Join}
 if($j.Native.Interactive -and $j.Native.Width -eq 1518 -and $j.Native.Height -eq 814){
   $e.CloseChat=Step 'Join click 580 410,Join wait 900,Host npc99 pair'
 }elseif($j.Native.Close -and $j.Native.Close.Point.Visible){
   $p=$j.Native.Close.Point;$e.CloseChat=Step "Join click $($p.X) $($p.TopY),Host wait 850,Host npc99 pair"
 }else{$e.CloseChat=Step 'Join key 27 200,Host wait 850,Host npc99 pair'}
 Save
 }
 Require ((Read $e.CloseChat Join).Native.Control) 'Stock close did not restore roaming'
 $e.Travel=Step 'Host npc99 twophysician'
 Until Before {param($h,$j) $h.Native.Map -eq 20507 -and $j.Native.Map -eq 20507 -and $h.Native.Control -and $j.Native.Control}
 $e.Start=Step 'Host npc99 duel'
 Until Invited {param($h,$j) $h.Battle.HostState -and $j.Battle.Invitation -and [guid]$j.Battle.Invitation -ne [guid]::Empty}
 $e.Consent=Step 'Join npc99 consent';$e.Volunteer=Step 'Join npc99 volunteer,Host npc99 observe';Save
 $e.Trial=Step 'Host npc99 trial'
 $a=Read $e.Trial Host;$trial=$a.Battle.LastTrial|ConvertFrom-Json
 Require ($trial.LocalActorId -eq -1 -and !$trial.isAI -and $trial.ProjectedSkill -eq 40202) 'Projected student did not enter'
 $e.Encounter=($a.Battle.ActionGate|ConvertFrom-Json).Encounter;Save
 Until Attached {param($h,$j) $j.Battle.RemoteState -and ($j.Battle.RemoteState|ConvertFrom-Json).actors.Count -eq 3 -and $j.Battle.JoinPanel.Visible}
 $route=(Read $e.Attached Host).Battle.Driver.Route
 Require ($route.Target -eq 20841 -and $route.Cells.Count -gt 4) 'Unverified physician grid'
 $route|Add-Member NoteProperty Encounter $e.Encounter
 $route|ConvertTo-Json -Depth 5|Set-Content "$r/control/battle101-route-$(([guid]$e.Encounter).ToString('N')).json" -Encoding UTF8
 $e.Armed=Step 'Join npc99 gueststrike,Host npc99 gueststrike';Save
 Until Finished {param($h,$j,$tag) Test-UiSharedWin $b $tag $e.Encounter} 60
 $e.After=Step 'Host npc99 aftertrial,Host npc99 pair'
 $e.Status='PASS';Save
}catch{$e.Error=$_.Exception.Message;$e.Status='FAIL';Save;throw}
