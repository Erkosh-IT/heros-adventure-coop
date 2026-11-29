param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Primary)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path;$r=(Resolve-Path $Run).Path;$p=(Resolve-Path $Primary).Path;$b="$r/results"
$file="$p/results/ui-notice-reference.json";$e=Get-Content $file -Raw|ConvertFrom-Json
if($e.Lab -cne (Split-Path $r -Leaf) -or !(Test-Path "$r/stock-qa-ready.txt")){throw 'Expected prepared native probe'}
function Record($key,$value){$e|Add-Member NoteProperty $key $value -Force;$e|ConvertTo-Json -Depth 7|Set-Content $file -Encoding UTF8}
function Pair($key){$t=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines 'Host npc99 pair' -Wait;Record $key $t;$t}
function JoinRead($t){$v=Get-Content "$b/npc99-$t-Join/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json;if($v.Battle.JoinPanel.GameUiHash -cne $e.Pins.'HerosAdventureCoop.GameUi.dll' -or $v.Battle.JoinPanel.ViewsHash -cne $e.Pins.'HerosAdventureCoop.Views.dll'){throw 'Unexpected installed UI'};$v}
function Notice($v){@($v.Battle.JoinPanel.Notices.Tmp+$v.Battle.JoinPanel.Notices.Legacy|Where-Object {$_.Path -like '*/GameInfoUI/AgeTip/*'}).Count -gt 0}
$t=Pair NativeBefore;$j=JoinRead $t
if(!(Notice $j) -and (Test-Path "$r/control/ui-scoped.flag")){
 $tag=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction open;Record NativeOpened $tag
 [IO.File]::WriteAllText("$r/control/ui-$($j.PID)-size.flag",'Resize the already-open native-connected stash')
 $t=Pair Small;$j=JoinRead $t
 Record Scaled ($j.Native.Width -eq 1024 -and $j.Native.Height -eq 576 -and $j.Panel.Visible -and $j.Battle.JoinPanel.Stash.Visible)
 $source=JoinRead $e.Before
 $labels=@($source.Battle.JoinPanel.Notices.Tmp)
 $title=@($labels|Where-Object {$_.Path -like '*/GameInfoUI/AgeTip/*/TxtTitle'})
 $body=@($labels|Where-Object {$_.Path -like '*/GameInfoUI/AgeTip/*/TxtTip'})
 if($title.Count -ne 1 -or $body.Count -ne 1){throw 'No original game-owned announcement to reopen'}
 @{Title=$title[0].Text;Body=$body[0].Text}|ConvertTo-Json|Set-Content "$r/control/ui-$($j.PID)-reopen.json" -Encoding UTF8
 $t=Pair NativeReopened;$j=JoinRead $t;Record NativeReopenReadback $j.Battle.JoinPanel.StockOpen
}
if(Notice $j){
 try{$tag=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction open;Record NativeAttempt $tag}catch{Record NativeAttemptError $_.Exception.Message}
 $t=Pair NativeBlocked;$j=JoinRead $t
 Record NativeGate ([bool]$e.NativeAttempt -and (Notice $j) -and $j.Panel.DialogueOwnsInput -and !$j.Panel.Open -and !$j.Battle.JoinPanel.Stash.Visible)
 $close=if(Test-Path "$r/control/ui-scoped.flag"){"ui-$($j.PID)-close.flag"}else{'ui-stock-close.flag'}
 [IO.File]::WriteAllText("$r/control/$close",'Invoke only the uniquely observed native close button')
 $t=Pair NativeDismissed;$j=JoinRead $t
 Record StockCloseReadback $j.Battle.JoinPanel.StockButton
 if(Notice $j){throw 'Native stock close not positively identified; guest retained'}
}
$size=if(Test-Path "$r/control/ui-scoped.flag"){"ui-$($j.PID)-size.flag"}else{'ui-join-1024x576.flag'}
[IO.File]::WriteAllText("$r/control/$size",'Use the actual native Unity render size')
try{$tag=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -JoinAction open;Record NativeOpened $tag}catch{Record NativeOpenError $_.Exception.Message}
$t=Pair Small;$j=JoinRead $t
Record Scaled ($j.Native.Width -eq 1024 -and $j.Native.Height -eq 576 -and $j.Panel.Visible -and $j.Battle.JoinPanel.Stash.Visible)
if($e.Scaled -and $e.PersonalObserved){& "$m/playable98/qa/Step-Lab.ps1" -Run $r -End|Out-Null}
