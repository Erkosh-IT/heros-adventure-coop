param(
 [Parameter(Mandatory)][string]$Run,
 [Parameter(Mandatory)][string]$Primary,
 [ValidatePattern('^[0-9A-F]{64}$')][string]$Views='3E561C1CBDF544144464DC396C6A7A321CFC9461C2BA171DE786EC8E1AF37E7D',
 [ValidatePattern('^[0-9A-F]{64}$')][string]$GameUi='D3C225EC0A3DAC5BE4CAFCF5A143612B9BE4F507BFA5806B73F10F8AFEF196F0',
 [ValidateSet('narrow-candidate','new-narrow-candidate')][string]$ProductDirectory='narrow-candidate')
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$p=(Resolve-Path $Primary).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path
$original=Get-Content "$p/results/ui-notice-nativeonly.json" -Raw|ConvertFrom-Json
if($original.Status -cne 'PASS' -or $original.Lab -cne (Split-Path $r -Leaf)){throw 'Original pair must finish before optional comparison'}
$vpin=$Views;$gpin=$GameUi
$e=[ordered]@{Status='RUNNING';Views=$vpin;GameUi=$gpin}
function Save{$e|ConvertTo-Json -Depth 6|Set-Content "$r/results/narrow-comparison.json" -Encoding UTF8}
function Step($s){& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $s -Wait}
function Pair($label){$t=Step 'Host npc99 pair';$e[$label]=$t;Save;$t}
function View($t,$role){$z=Get-Content "$r/results/npc99-$t-$role/readback.json" -Raw|ConvertFrom-Json;if($z.Battle.JoinPanel.ViewsHash -cne $vpin -or $z.Battle.JoinPanel.GameUiHash -cne $gpin){throw "$role product pins differ"};$z}
try{
 $e.Closed=Step 'Host close,Join close';Save
 & "$PSScriptRoot/Restage.ps1" -Run $r -ClosedStage $e.Closed -Views $vpin -GameUi $gpin -ProductDirectory $ProductDirectory|Out-Host
 $e.Start=Step 'Host restart,Join restart'
 $e.Load=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load;Save
 $t=Pair Before;$j=View $t Join;$null=View $t Host
 if($j.Battle.JoinPanel.Notices.Tmp.Count -gt 0){
  [IO.File]::WriteAllText("$r/control/ui-$($j.PID)-close.flag",'Use the known native close button')
  $t=Pair Dismissed;$j=View $t Join
  if($j.Battle.JoinPanel.Notices.Tmp.Count -gt 0){throw 'Notice retained; no input directed at a hidden panel'}
 }
 $e.Open=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction open;Save
 [IO.File]::WriteAllText("$r/control/ui-$($j.PID)-size.flag",'Scale selected compact stash')
 $t=Pair Small;$j=View $t Join
 if($j.Native.Width -ne 1024 -or $j.Native.Height -ne 576 -or !$j.Panel.Visible -or !$j.Panel.Selected){throw 'Missing real selected narrow panel'}
 $old=Get-Content "$p/results/ui-notice-reference.json" -Raw|ConvertFrom-Json
 $prior=Get-Content "$m/build/$($old.Lab)/results/npc99-$($old.Small)-Join/readback.json" -Raw|ConvertFrom-Json
 if($prior.Native.Width -ne 1024 -or $prior.Native.Height -ne 576 -or !$prior.Panel.Visible){throw 'Original resolution evidence missing'}
 $prev=$prior.Battle.JoinPanel.Stash.Buttons|Where-Object Name -ceq 'Close'
 $next=$j.Battle.JoinPanel.Stash.Buttons|Where-Object Name -ceq 'Close'
 $e.CloseYBefore=$prev.Y;$e.CloseYAfter=$next.Y
 if($e.CloseYAfter-$e.CloseYBefore -lt 35){throw 'Panel did not move below original tracker overlap'}
 foreach($x in $j.Battle.JoinPanel.Stash.Buttons){if($x.X -lt 0 -or $x.X -ge 1024 -or $x.Y -lt 0 -or $x.Y -ge 576){throw 'Control outside resized viewport'}}
 $e.Status='PASS';Save
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
