param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Primary)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$p=(Resolve-Path $Primary).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path
if((Split-Path $r) -cne "$m\build" -or (Split-Path $p) -cne "$m\build" -or $r -ceq $p){throw 'Two distinct prepared UI labs required'}
$pins=Get-Content "$r/control/ui-pins.json" -Raw|ConvertFrom-Json
$current=Get-Content "$p/control/ui-pins.json" -Raw|ConvertFrom-Json
foreach($k in 'HerosAdventureCoop.Views.dll','HerosAdventureCoop.GameUi.dll'){if($current.$k -cne $pins.$k){throw 'Supplementary test pair differs'}}
$results=[ordered]@{Lab=(Split-Path $r -Leaf);Pins=$pins;Status='RUNNING'}
function Save{$results|ConvertTo-Json -Depth 6|Set-Content "$p/results/ui-notice-reference.json" -Encoding UTF8}
function Step($lines){& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $lines -Wait}
function Read($t,$s){Get-Content "$r/results/npc99-$t-$s/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
try{
 & "$m/battle100/qa/Start-BattleLab.ps1" -Run $r -CandidateHash '247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'|Out-Host
 $results.NoticeShortcut=Step 'Host npc99 stashkey,Join npc99 stashkey,Host npc99 pair';Save
 $results.NoticeObserved=$true;$results.NoticeGated=$true;$close=@()
 foreach($s in 'Host','Join'){
  $v=Read $results.NoticeShortcut $s;$u=$v.Battle.JoinPanel
  if($u.GameUiHash -cne $pins.'HerosAdventureCoop.GameUi.dll' -or $u.ViewsHash -cne $pins.'HerosAdventureCoop.Views.dll'){throw "Unknown $s pair"}
  if(!@($u.Notices.Tmp+$u.Notices.Legacy|Where-Object {$_.Path}).Count){$results.NoticeObserved=$false}
  if($v.Panel.Open -or $u.Stash.Visible){
   $results.NoticeGated=$false;$button=$u.Stash.Buttons|Where-Object Name -ceq 'Close'|Select-Object -First 1
   if(!$button){throw 'Visible stash missing close control'};$close+="$s click $($button.X) $($button.Y)"
  }
 }
 $close+='Host click 1200 210','Join click 1200 210','Host npc99 stashkey','Join npc99 stashkey','Host npc99 pair'
 $results.Dismissed=Step ($close -join ',');Save
 foreach($s in 'Host','Join'){$v=Read $results.Dismissed $s;if(!$v.Panel.Visible -or !$v.Battle.JoinPanel.Stash.Visible){throw "$s did not open clean stash after notice"}}
 $results.BeforeLoot=Step 'Host npc99 stashkey,Join npc99 stashkey,Host npc99 pair';Save
 $results.Search=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction search
 $results.Personal=Step 'Host npc99 pair';Save
 $h=Read $results.BeforeLoot Host;$j=Read $results.BeforeLoot Join;$hz=Read $results.Personal Host;$jz=Read $results.Personal Join
 $results.PersonalObserved=($jz.Native.Pills -eq $j.Native.Pills+2 -and $hz.Native.Pills -eq $h.Native.Pills -and $hz.Panel.Available -eq $h.Panel.Available -and $jz.Panel.Available -eq $j.Panel.Available)
 [IO.File]::WriteAllText("$r/control/ui-join-1024x576.flag",'Disposable Join presentation test')
 $results.Small=Step 'Join wait 2600,Join npc99 stashkey,Host npc99 pair';Save
 $small=Read $results.Small Join
 $results.Scaled=($small.Native.Width -eq 1024 -and $small.Native.Height -eq 576 -and $small.Battle.JoinPanel.Stash.Visible)
 $results.Status=if($results.NoticeObserved -and $results.NoticeGated){'PASS'}elseif(!$results.NoticeGated){'FAIL'}else{'UNVERIFIED'};Save
}catch{$results.Error=$_.Exception.Message;$results.Status='FAIL';Save;throw}
finally{if((Test-Path "$r/results/events.txt") -and !(Test-Path "$r/results/done.txt")){& "$m/playable98/qa/Step-Lab.ps1" -Run $r -End|Out-Null}}
