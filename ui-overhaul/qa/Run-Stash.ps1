param([Parameter(Mandatory)][string]$Run,[switch]$ResumeAfterDeposit)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results"
$index=[ordered]@{Status='RUNNING';Tests=[ordered]@{}}
function Log{$index|ConvertTo-Json -Depth 7|Set-Content "$b/ui-stash.json" -Encoding UTF8}
function Step($lines){& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $lines -Wait}
function Read($t,$role){Get-Content "$b/npc99-$t-$role/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json}
function Pair($label,$actions=''){
 if($actions){$actions+=',Host wait 900,'}
 $tag=Step ($actions+'Host npc99 pair');$index[$label]=$tag;Log;return $tag
}
function Require($v,$s){if(!$v){throw $s}}
function Button($t,$role,$name){
 $shot=Read $t $role
 $choices=@($shot.Battle.JoinPanel.Stash.Buttons|Where-Object {$_.Name -ceq $name -and $_.Enabled})
 Require ($choices.Count -eq 1) "Missing enabled $role $name at $t"
 $p=$choices[0];Require ($p.X -ge 0 -and $p.Y -ge 0 -and $p.X -lt $shot.Native.Width -and $p.Y -lt $shot.Native.Height) 'Bad screen geometry'
 "$role click $($p.X) $($p.Y)"
}
try{
 if($ResumeAfterDeposit){
  $last=Get-Content "$b/ui-stash.json" -Raw|ConvertFrom-Json
  foreach($k in 'Before','Open','Selected'){$index[$k]=$last.$k}
  $cmd=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
  Require ((Get-Content $cmd.FullName -TotalCount 1) -match '^Host click \d+ \d+$' -and (Get-Content "$b/$($cmd.BaseName).status" -Raw).Trim() -ceq 'OK') 'Require completed deposit click'
  $index.Deposit=$cmd.BaseName;Log
 }else{
 $t=Pair Before
 Require (!(Read $t Host).Battle.JoinPanel.Stash.Visible -and !(Read $t Join).Battle.JoinPanel.Stash.Visible) 'Stash was open on launch'
 $t=Pair Open 'Host npc99 stashkey,Join npc99 stashkey'
 $h=Read $t Host;$j=Read $t Join
 Require ($h.Battle.JoinPanel.Stash.Visible -and $j.Battle.JoinPanel.Stash.Visible -and $h.Panel.Ready -and $j.Panel.Ready) 'Hidden or unready compact stash'
 $index.Tests.Open='PASS';Log
 $t=Pair Selected ((Button $t Host 'StashRow_23204')+','+(Button $t Join 'StashRow_23204'))
 $t=Pair Deposit (Button $t Host 'Deposit')
 }
 $t=$index.Deposit
 $dismiss=@()
 foreach($s in 'Host','Join'){
  if((Read $t $s).Battle.JoinPanel.Stash.Visible){$dismiss+=Button $t $s 'Close'}
 }
 $dismiss+='Host click 1200 210','Join click 1200 210'
 $index.DismissNotice=Pair Dismissed ($dismiss -join ',')
 $tests="$m/playable98/qa/Step-Lab.ps1"
 $native=& $tests -Run $r -Restart Host -HostAction load
 $index.HostReload=$native;Log
 $t=Pair Credit
 $h=Read $t Host;$j=Read $t Join
 Require ($h.Panel.Local -eq 1 -and $j.Panel.Local -eq 0 -and $h.Panel.Available -eq 1 -and $j.Panel.Available -eq 1 -and $h.Panel.Revision -eq $j.Panel.Revision) 'Native/stash deposit balance mismatch'
 $index.Tests.Deposit='PASS';Log
 if(!$j.Battle.JoinPanel.Stash.Visible){$t=Pair JoinOpen 'Join npc99 stashkey'}
 $t=Pair JoinSelected (Button $t Join 'StashRow_23204')
 $t=Pair Withdrawal (Button $t Join 'Withdraw')
 $native=& $tests -Run $r -Restart Join -JoinAction load
 $index.JoinReload=$native;Log
 $t=Pair Settled
 $h=Read $t Host;$j=Read $t Join
 Require ($h.Panel.Local -eq 1 -and $j.Panel.Local -eq 1 -and $h.Panel.Available -eq 0 -and $j.Panel.Available -eq 0 -and $h.Panel.Reserved -eq 0 -and $j.Panel.Reserved -eq 0) 'Native/stash withdrawal balance mismatch'
 $index.Tests.Withdrawal='PASS';$index.Status='PASS';Log
}catch{$index.Error=$_.Exception.Message;$index.Status='FAIL';Log;throw}
