param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$b="$r/results";$c="$r/control"
if(!(Test-Path "$c/battle101-single.flag") -or (Test-Path "$b/done.txt") -or !(Test-Path "$r/Dual.wsb")){throw 'Expected live single-game guest'}
[xml]$isolation=Get-Content "$r/Dual.wsb" -Raw
if($isolation.Configuration.Networking -cne 'Disable' -or $isolation.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Wrong isolation'}
$v=Get-Content "$b/battle101-solo-Lose.json" -Raw|ConvertFrom-Json
if($v.Status -cne 'PASS' -or !$v.AbandonConfirmed -or $v.Control -or $v.NewGraphs -cnotcontains 'dead'){throw 'Missing native control defeat'}
$ref="$m/build/thelastgame-dual-4f494ded87/results/settlement-067.png"
$expected='845007271E6FD325BD1A2AE273BA22922EE7CA2439A7B72CFE47B6783B6B56DD'
if((Get-FileHash $ref).Hash -cne $expected){throw 'Unknown prompt reference'}
$helper=[IO.File]::ReadAllText("$m/battle100/qa/Guest-AdvanceDefeat.ps1")
$helper=$helper.Replace('$peerGame.Count -ne 1','$peerGame.Count -ne 0 -or !(Test-Path "$PSScriptRoot/battle101-single.flag")').Replace('$jh=$peerGame[0].MainWindowHandle','$jh=[IntPtr]::Zero').Replace('[void][HeroDualUI]::ShowWindowAsync($jh,6);','').Replace(';[void][HeroDualUI]::ShowWindowAsync($jh,9)','')
[IO.File]::WriteAllText("$c/Guest-AdvanceDefeat.ps1",$helper,[Text.UTF8Encoding]::new($true))
if(!(Test-Path "$b/settlement-990.png")){[IO.File]::Copy($ref,"$b/settlement-990.png")}
@{Stage=$v.Result;Screen=(Get-FileHash "$b/npc99-$($v.Result)-Host/screen.png").Hash;BlockedFile='settlement-990.png';BlockedScreen=$expected}|ConvertTo-Json|Set-Content "$c/battle100-settle.json" -Encoding ASCII
try{
 for($n=0;$n -lt 4;$n++){
   $tag=& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host npc99 settle' -Wait
   if(Test-Path "$b/settlement-$tag.json"){break}
   if(!(Test-Path "$b/settlement-$tag-firewall.json")){throw "No verified click at $tag"}
 }
 if(!(Test-Path "$b/settlement-$tag.json")){throw 'No native settlement click delivered'}
 $read=& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host npc99 observe' -Wait
 $doc=Get-Content "$b/npc99-$read-Host/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
 if($doc.PID -ne $v.PID -or $doc.Native.Control -or $doc.Battle.HostState){throw 'Unexpected post-defeat native readback'}
 @{Status='CAPTURED';PID=$doc.PID;Click=$tag;Readback=$read;Native=$doc.Native;Screen=(Get-FileHash "$b/npc99-$read-Host/screen.png").Hash}|ConvertTo-Json -Depth 8|Set-Content "$b/battle101-solo-defeat-followup.json" -Encoding UTF8
}finally{[IO.File]::Copy("$m/battle100/qa/Guest-AdvanceDefeat.ps1","$c/Guest-AdvanceDefeat.ps1",$true)}
