param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Primary)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$p=(Resolve-Path $Primary).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path
$e=[ordered]@{Lab=(Split-Path $r -Leaf);Status='RUNNING';Pins=(Get-Content "$r/control/ui-pins.json" -Raw|ConvertFrom-Json)}
function Save{$e|ConvertTo-Json -Depth 7|Set-Content "$p/results/ui-notice-nativeonly.json" -Encoding UTF8}
function Pair($key){$t=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines 'Host npc99 pair' -Wait;$e[$key]=$t;Save;$t}
function Read($t,$s){Get-Content "$r/results/npc99-$t-$s/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json}
function Verify($v){
 $probe=$v.Battle.JoinPanel
 if($probe.ViewsHash -cne $e.Pins.'HerosAdventureCoop.Views.dll' -or $probe.GameUiHash -cne $e.Pins.'HerosAdventureCoop.GameUi.dll'){throw 'Unknown observed pair'}
 if(!@($probe.Notices.Tmp+$probe.Notices.Legacy|Where-Object {$_.Path -like '*/GameInfoUI/AgeTip/*/TxtTitle' -and $_.Text -like '*Du Gu Jianyi*'}).Count){throw "Original stock announcement absent on $($v.Role)"}
 if($v.Panel.Open -or $probe.Stash.Visible -or !$v.Panel.DialogueOwnsInput){throw "Compact stash did not yield to the stock announcement on $($v.Role)"}
}
try{
 $t=Pair Before;foreach($s in 'Host','Join'){Verify (Read $t $s)}
 $e.NativeAttempt=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -HostAction open -JoinAction open;Save
 $t=Pair NativeBlocked
 foreach($s in 'Host','Join'){
  $v=Read $t $s;Verify $v
  $a=Get-Content "$r/results/stash98-$($e.NativeAttempt)-$s/readback.json" -Raw|ConvertFrom-Json
  if($a.Action -cne 'open' -or $a.PID -ne $v.PID -or $a.Panel.Open -or !$a.Panel.DialogueOwnsInput){throw "Native open attempt on $s did not yield"}
 }
 $e.Status='PASS';Save
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
