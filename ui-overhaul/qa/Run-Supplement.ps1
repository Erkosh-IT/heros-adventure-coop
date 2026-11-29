param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Primary)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path;$r=(Resolve-Path $Run).Path;$p=(Resolve-Path $Primary).Path
if((Split-Path $r) -cne "$m\build" -or (Split-Path $p) -cne "$m\build" -or $r -ceq $p){throw 'Independent staged UI labs required'}
$pins=Get-Content "$r/control/ui-pins.json" -Raw|ConvertFrom-Json
$base=Get-Content "$p/control/ui-pins.json" -Raw|ConvertFrom-Json
foreach($k in 'HerosAdventureCoop.Views.dll','HerosAdventureCoop.GameUi.dll'){if($pins.$k -cne $base.$k){throw 'Candidate mismatch'}}
$out="$p/results/ui-notice-reference.json"
if(Test-Path $out){Copy-Item $out "$p/results/ui-notice-retry-$([DateTime]::UtcNow.Ticks).json"}
$e=[ordered]@{Lab=(Split-Path $r -Leaf);Pins=$pins;Status='RUNNING';Errors=[ordered]@{}}
function Save{$e|ConvertTo-Json -Depth 6|Set-Content $out -Encoding UTF8}
function TryStep($key,$lines){
 try{$t=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $lines -Wait;$e[$key]=$t;Save;return $t}
 catch{$e.Errors[$key]=$_.Exception.Message;Save;return $null}
}
function Observe($key){$t=TryStep $key 'Host npc99 pair';if(!$t){throw 'Paired observation unavailable; guest retained'};$t}
function Read($t,$s){$v=Get-Content "$r/results/npc99-$t-$s/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json;if($v.Battle.JoinPanel.GameUiHash -cne $pins.'HerosAdventureCoop.GameUi.dll' -or $v.Battle.JoinPanel.ViewsHash -cne $pins.'HerosAdventureCoop.Views.dll'){throw 'Wrong observed pair'};$v}
function Notice($v){@($v.Battle.JoinPanel.Notices.Tmp+$v.Battle.JoinPanel.Notices.Legacy|Where-Object {$_.Path}).Count -gt 0}
$t=Observe Before
$j=Read $t Join
$e.NoticePresent=Notice $j;$e.NativeFocusState=$j.Panel.DialogueOwnsInput;Save
$sent=TryStep NoticeInput 'Join npc99 stashkey'
$t=Observe NoticeShortcut;$j=Read $t Join
$e.NoticeObserved=Notice $j
$e.NoticeGated=([bool]$sent -and $e.NoticeObserved -and !$j.Panel.Open -and !$j.Battle.JoinPanel.Stash.Visible);Save
if($j.Panel.Visible){$z=$j.Battle.JoinPanel.Stash.Buttons|Where-Object Name -ceq 'Close'|Select-Object -First 1;if($z){$null=TryStep CloseStash "Join click $($z.X) $($z.Y)"}}
$null=TryStep DismissInput 'Join click 1200 210'
$t=Observe Dismissed;$j=Read $t Join
$e.DismissedNotice=!(Notice $j);Save
$e.BeforeLoot=$t;Save
try{$e.Search=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction search}catch{$e.Errors.Search=$_.Exception.Message};Save
$t=Observe Personal;$h=Read $e.BeforeLoot Host;$j=Read $e.BeforeLoot Join;$hz=Read $t Host;$jz=Read $t Join
$e.PersonalObserved=($jz.Native.Pills -eq $j.Native.Pills+2 -and $hz.Native.Pills -eq $h.Native.Pills -and $hz.Panel.Available -eq $h.Panel.Available -and $jz.Panel.Available -eq $j.Panel.Available);Save
[IO.File]::WriteAllText("$r/control/ui-join-1024x576.flag",'Disposable game resolution')
$null=TryStep OpenSmall 'Join wait 3000,Join npc99 stashkey'
$t=Observe Small;$j=Read $t Join
if($j.Native.Width -eq 1024 -and !$j.Panel.Visible -and !(Notice $j)){
 try{$e.NativeOpen=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction open}catch{$e.Errors.NativeOpen=$_.Exception.Message};Save
 $t=Observe Small;$j=Read $t Join
}
$e.Scaled=($j.Native.Width -eq 1024 -and $j.Native.Height -eq 576 -and $j.Battle.JoinPanel.Stash.Visible)
$e.Status=if($e.NoticeObserved -and $sent){if($e.NoticeGated){'PASS'}else{'FAIL'}}else{'UNVERIFIED'};Save
# Leave a running guest available for targeted recovery until all independent checks pass.
if($e.Status -ceq 'PASS' -and $e.Scaled -and $e.PersonalObserved){& "$m/playable98/qa/Step-Lab.ps1" -Run $r -End|Out-Null}
