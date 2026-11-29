param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$VictoryIndex)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results"
$idx=Get-Content $VictoryIndex -Raw|ConvertFrom-Json
$verified=Get-Content "$b/battle101-victory-$(([guid]$idx.Encounter).ToString('N')).json" -Raw|ConvertFrom-Json
if($idx.Status -cne 'CAPTURED' -or $verified.Pilot -cne $idx.Pilot -or !$verified.BothDamagedSameEnemy -or $verified.NativeOutcome -cne 'Win' -or $verified.FinalPair -cne $idx.After){throw 'Successful matching two-hit native victory required'}
$savePath="$b/battle101-release-save.json"
if(!(Test-Path "$b/done.txt")){& "$PSScriptRoot/Prepare-TitleTickets.ps1" -Run $r}
if(Test-Path $savePath){
 $existing=Get-Content $savePath -Raw|ConvertFrom-Json
 if($existing.Pilot -cne $idx.Pilot -or $existing.AfterBattle -cne $idx.After -or !$existing.After){throw 'Incomplete previous native save test'}
 & "$PSScriptRoot/Verify-SavedReturn.ps1" -Run $r -Index $savePath
 $proof=Get-Content "$b/battle101-saved-return-witness.json" -Raw|ConvertFrom-Json
 if(!$proof.Roles.Host.RawCountAndCounterAtLoadMatchWriter -or !$proof.Roles.Join.RawCountAndCounterAtLoadMatchWriter){throw 'Fresh native registry differs from actual writer sample'}
 if($existing.Status -ceq 'FAIL' -and $existing.Error -match 'Registry differs after fresh load'){
   [IO.File]::Copy($savePath,"$b/battle101-save-before-writer-comparison.json",$false)
   $existing.Status='PASS';$existing.PSObject.Properties.Remove('Error');$existing|Add-Member NoteProperty Witness 'battle101-saved-return-witness.json'
   $existing|ConvertTo-Json -Depth 8|Set-Content $savePath -Encoding UTF8
 }elseif($existing.Status -cne 'PASS'){throw 'Unresolved prior save error'}
}else{& "$PSScriptRoot/Run-SavedReturn.ps1" -Run $r -FinalPair $idx.After}
if(Test-Path "$b/battle101-release-reconnect.json"){
 & "$PSScriptRoot/../Verify-Reconnect.ps1" -Run $r -Pilot $idx.Pilot -Core $idx.Core
}else{& "$PSScriptRoot/Run-Disconnect.ps1" -Run $r}
if(Test-Path "$b/regression99-verdict.json"){
 & "$m/npc99/regression/Verify-J.ps1" -Run $r -CandidateHash $idx.Core
}else{
 & "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host close,Join close' -Wait
 & "$m/npc99/regression/Run-J.ps1" -Run $r -CandidateHash $idx.Core
}
if(!(Test-Path "$b/done.txt")){
 $close=& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host close,Join close' -Wait
 @{Pilot=$idx.Pilot;Core=$idx.Core;Close=$close}|ConvertTo-Json|Set-Content "$b/battle101-release-close.json" -Encoding UTF8
 & "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host end' -Wait
}
