param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results"
if(Test-Path "$b/ui-stash.json"){Copy-Item "$b/ui-stash.json" "$b/ui-stash-superseded-$([DateTime]::UtcNow.Ticks).json"}
$i=[ordered]@{Status='RUNNING';Pins=(Get-Content "$r/control/ui-pins.json" -Raw|ConvertFrom-Json)}
function Save{$i|ConvertTo-Json -Depth 6|Set-Content "$b/ui-stash.json" -Encoding UTF8}
function Step($lines){& "$m/battle102/qa/Send102.ps1" -Run $r -Lines $lines -Wait}
function Read($t,$s){Get-Content "$b/npc99-$t-$s/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json}
function Pair($key,$lines=''){
 if($lines){$lines+=',Host wait 950,'};$t=Step ($lines+'Host npc99 pair');$i[$key]=$t;Save
 $h=Read $t Host;$j=Read $t Join
 foreach($v in $h,$j){if($v.Battle.JoinPanel.GameUiHash -cne $i.Pins.'HerosAdventureCoop.GameUi.dll' -or $v.Battle.JoinPanel.ViewsHash -cne $i.Pins.'HerosAdventureCoop.Views.dll'){throw "UI pair not attested on $($v.Role)"}}
 $t
}
function Require($a,$why){if(!$a){throw $why}}
function Button($t,$s,$name){$v=Read $t $s;$z=@($v.Battle.JoinPanel.Stash.Buttons|Where-Object {$_.Enabled -and $_.Name -ceq $name});Require ($z.Count -eq 1) "Missing $s $name at $t";"$s click $($z[0].X) $($z[0].Y)"}
function IsNotice($v){$n=$v.Battle.JoinPanel.Notices;@($n.Tmp|Where-Object {$_}).Count -gt 0 -or @($n.Legacy|Where-Object {$_}).Count -gt 0}
try{
 $t=Pair Before;$h=Read $t Host;$j=Read $t Join
 $i.Initial=@{Host=$h.Native.Pills;Join=$j.Native.Pills;Available=$h.Panel.Available};Save
 Require ($h.Native.Pills -ge 1 -and $h.Panel.Revision -eq $j.Panel.Revision -and $h.Panel.Available -eq $j.Panel.Available -and !$h.Panel.Pending -and !$j.Panel.Pending) 'Fresh native checkpoint required'
 $keys=@();$dismiss=@()
 foreach($s in 'Host','Join'){if(IsNotice (Read $t $s)){$keys+="$s npc99 stashkey";$dismiss+="$s click 1200 210"}}
 if($keys.Count){
  $t=Pair NoticeShortcut ($keys -join ',')
  foreach($s in 'Host','Join'){if(IsNotice (Read $t $s)){Require (!(Read $t $s).Panel.Open) 'Native notice focus leaked'}}
  $t=Pair Dismissed ($dismiss -join ',')
  foreach($s in 'Host','Join'){Require (!(IsNotice (Read $t $s))) 'Stock notice failed to dismiss'}
 }
 $t=Pair Open 'Host npc99 stashkey,Join npc99 stashkey'
 Require ((Read $t Host).Panel.Visible -and (Read $t Join).Panel.Visible) 'Stash did not open on both roles'
 $t=Pair Selected ((Button $t Host 'StashRow_23204')+','+(Button $t Join 'StashRow_23204'))
 $t=Pair Deposit (Button $t Host 'Deposit')
 $i.HostReload=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -Restart Host -HostAction load;Save
 $t=Pair Credit;$h=Read $t Host;$j=Read $t Join
 Require ($h.Native.Pills -eq $i.Initial.Host-1 -and $j.Native.Pills -eq $i.Initial.Join -and $h.Panel.Available -eq $i.Initial.Available+1 -and $j.Panel.Available -eq $h.Panel.Available) 'Native deposit balance mismatch'
 if(!$j.Panel.Visible){$t=Pair JoinOpen 'Join npc99 stashkey'}
 if(!(Read $t Join).Panel.Selected){$t=Pair JoinSelected (Button $t Join 'StashRow_23204')}
 $t=Pair Withdrawal (Button $t Join 'Withdraw')
 $i.JoinReload=& "$m/playable98/qa/Step-Lab.ps1" -Run $r -Restart Join -JoinAction load;Save
 $t=Pair Settled;$h=Read $t Host;$j=Read $t Join
 Require ($h.Native.Pills -eq $i.Initial.Host-1 -and $j.Native.Pills -eq $i.Initial.Join+1 -and $h.Panel.Available -eq $i.Initial.Available -and $j.Panel.Available -eq $h.Panel.Available -and $h.Panel.Reserved -eq 0) 'Native withdrawal balance mismatch'
 $i.Status='PASS';Save
}catch{$i.Status='FAIL';$i.Error=$_.Exception.Message;Save;throw}
