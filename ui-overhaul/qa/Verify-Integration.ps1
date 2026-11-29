param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/SharedWin.ps1"
$r=(Resolve-Path $Run).Path;$b="$r/results";$m=(Resolve-Path "$PSScriptRoot/../..").Path
$checks=[ordered]@{};$missing=New-Object Collections.Generic.List[string]
function Test($name,[scriptblock]$test){try{if(!(&$test)){throw "Observed mismatch: $name"};$checks[$name]='PASS'}catch{$message=$_.Exception.Message;$checks[$name]=if($message -match 'Missing evidence stage|find path|Missing real frame'){'UNVERIFIED'}else{'FAIL'};$missing.Add("$name - $message")}}
function ReadStage($t,$role){
 if([string]$t -cnotmatch '^\d{3}$'){throw 'Missing evidence stage'}
 $src="$b/npc99-$t-$role"
 if((Get-Item "$src/screen.png").Length -lt 1024){throw 'Missing real frame'}
 $v=Get-Content "$src/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
 Require ($v.Battle.JoinPanel.ViewsHash -ceq $pins.'HerosAdventureCoop.Views.dll' -and $v.Battle.JoinPanel.GameUiHash -ceq $pins.'HerosAdventureCoop.GameUi.dll') 'Evidence from another candidate'
 $v
}
function Require($v,$msg){if(!$v){throw $msg}}
$stash=if(Test-Path "$b/ui-stash.json"){Get-Content "$b/ui-stash.json" -Raw|ConvertFrom-Json}
$battle=if(Test-Path "$b/ui-battle.json"){Get-Content "$b/ui-battle.json" -Raw|ConvertFrom-Json}
$pins=Get-Content "$r/control/ui-pins.json" -Raw|ConvertFrom-Json
Test Isolation {([xml](Get-Content "$r/Dual.wsb" -Raw)).Configuration.Networking -ceq 'Disable' -and ([xml](Get-Content "$r/Dual.wsb" -Raw)).Configuration.ClipboardRedirection -ceq 'Disable'}
Test PairedInstalls {
 foreach($side in 'Host','Join'){
  $v=Get-Content "$b/gameui-installed-$side.json" -Raw|ConvertFrom-Json
  foreach($n in 'HerosAdventureCoop.Views.dll','HerosAdventureCoop.GameUi.dll'){Require ($v.$n -ceq $pins.$n -and (Get-FileHash "$r/control/npc99/$n").Hash -ceq $pins.$n) "Unknown installed $n"}
  Require ((Get-Content "$b/battle100-$side-installed.json" -Raw|ConvertFrom-Json).Pilot -ceq '2857FC8E3ED15E996AFD1D1EFA994EFB1619C3F37865BCFEE530C3C2339918A1') 'Wrong pilot'
 };$true
}
Test StashShortcutAndRendering {
 foreach($s in 'Host','Join'){
  $a=ReadStage $stash.Before $s;$z=ReadStage $stash.Open $s
  Require (!$a.Panel.Open -and !$a.Battle.JoinPanel.Stash.Visible -and $z.Panel.Open -and $z.Battle.JoinPanel.Stash.Visible -and $z.Panel.Ready) "Wrong $s visibility"
  $btn=$z.Battle.JoinPanel.Stash.Buttons
  Require (@($btn|Where-Object {$_.Name -ceq 'StashRow_23204'}).Count -eq 1) "Missing $s pill control"
  foreach($v in $btn){Require ($v.X -ge 0 -and $v.X -lt $z.Native.Width -and $v.Y -ge 0 -and $v.Y -lt $z.Native.Height) 'Off-screen control'}
 };$true
}
Test Deposit {
 $h=ReadStage $stash.Credit Host;$j=ReadStage $stash.Credit Join
 $h.Native.Pills -eq $stash.Initial.Host-1 -and $j.Native.Pills -eq $stash.Initial.Join -and $h.Panel.Available -eq $stash.Initial.Available+1 -and $j.Panel.Available -eq $h.Panel.Available -and $h.Panel.Revision -eq $j.Panel.Revision -and $h.PID -ne (ReadStage $stash.Before Host).PID
}
Test Withdrawal {
 $h=ReadStage $stash.Settled Host;$j=ReadStage $stash.Settled Join
 $h.Native.Pills -eq $stash.Initial.Host-1 -and $j.Native.Pills -eq $stash.Initial.Join+1 -and $h.Panel.Available -eq $stash.Initial.Available -and $j.Panel.Available -eq $h.Panel.Available -and $h.Panel.Reserved -eq 0 -and $j.Panel.Reserved -eq 0 -and $j.PID -ne (ReadStage $stash.Before Join).PID
}
Test AnnouncementModal {
 if($stash.NoticeShortcut){$h=ReadStage $stash.NoticeShortcut Host;$j=ReadStage $stash.NoticeShortcut Join}
 elseif(Test-Path "$b/ui-notice-nativeonly.json"){
  $s=Get-Content "$b/ui-notice-nativeonly.json" -Raw|ConvertFrom-Json
  Require ($s.Lab -cmatch '^thelastgame-dual-[a-f0-9]+$' -and $s.Status -ceq 'PASS') 'Undemonstrated stock announcement gate'
  $b="$m/build/$($s.Lab)/results";$h=ReadStage $s.NativeBlocked Host;$j=ReadStage $s.NativeBlocked Join
  foreach($role in 'Host','Join'){
   $z=if($role -ceq 'Host'){$h}else{$j}
   $request=Get-Content "$b/stash98-$($s.NativeAttempt)-$role/readback.json" -Raw|ConvertFrom-Json
   Require ($request.Action -ceq 'open' -and $request.PID -eq $z.PID -and !$request.Panel.Open -and $request.Panel.DialogueOwnsInput -and
    @($z.Battle.JoinPanel.Notices.Tmp+$z.Battle.JoinPanel.Notices.Legacy|Where-Object {$_.Path -like '*/GameInfoUI/AgeTip/*/TxtTitle'}).Count -gt 0) 'Delivered native Open proof absent'
  }
 }
 else{
  if(!(Test-Path "$b/ui-notice-reference.json")){throw 'Missing evidence stage for original announcement'}
  $s=Get-Content "$b/ui-notice-reference.json" -Raw|ConvertFrom-Json
  Require ($s.Lab -cmatch '^thelastgame-dual-[a-f0-9]+$') 'Invalid fresh announcement lab'
  $b="$m/build/$($s.Lab)/results"
  if($s.NoticeInput -and $s.NoticeGated){$h=ReadStage $s.NoticeShortcut Host;$j=ReadStage $s.NoticeShortcut Join}
  elseif($s.NativeAttempt -and $s.NativeGate){
   $j=ReadStage $s.NativeBlocked Join;$h=ReadStage $s.NativeBlocked Host
   $attempt=Get-Content "$b/stash98-$($s.NativeAttempt)-Join/readback.json" -Raw|ConvertFrom-Json
   Require ($attempt.PID -eq $j.PID -and $attempt.Action -ceq 'open' -and !$attempt.Panel.Visible -and $attempt.Panel.DialogueOwnsInput -and
    @($j.Battle.JoinPanel.Notices.Tmp+$j.Battle.JoinPanel.Notices.Legacy|Where-Object {$_.Path -like '*/GameInfoUI/AgeTip/*'}).Count -gt 0) 'Native API open did not yield to stock notice'
  }else{throw 'Missing evidence stage for delivered open attempt at visible announcement'}
 }
 $observed=@($h,$j|Where-Object {$_.Battle.JoinPanel.Notices.Tmp.Count -or $_.Battle.JoinPanel.Notices.Legacy.Count})
 $observed.Count -ge 1 -and !@($observed|Where-Object {$_.Panel.Open -or $_.Panel.Visible}).Count
}
Test Dialogue {
 $j=ReadStage $battle.Chat Join;$z=ReadStage $battle.ChatShortcut Join
 $j.Native.Dialogue -and !$j.Battle.JoinPanel.Stash.Visible -and !$j.Battle.JoinPanel.Visible -and $z.Native.Dialogue -and !$z.Battle.JoinPanel.Stash.Visible -and (ReadStage $battle.CloseChat Join).Native.Control
}
Test RemoteWalkAndIdle {
 $start=ReadStage $battle.Roaming Join;$end=ReadStage $battle.Walk Join
 $prior=Get-Content "$b/npc99-$($battle.Roaming)-Host/BepInEx.log" -Raw
 $current=Get-Content "$b/npc99-$($battle.Walk)-Host/BepInEx.log" -Raw
 Require ($start.PID -eq $end.PID -and $current.StartsWith($prior,[StringComparison]::Ordinal)) 'No continuous Host motion log'
 $stop='('+($end.Native.Grid -join ', ')+')'
 $new=$current.Substring($prior.Length)
 (($start.Native.Grid -join ',') -cne ($end.Native.Grid -join ',')) -and $new -match 'CHARACTER POSE .*pose=walk .*clip=\w+_walk' -and $new -match ('CHARACTER POSE .*pose=idle .*grid='+[regex]::Escape($stop))
}
Test PersonalLoot {
 $h=ReadStage $battle.Roaming Host;$j=ReadStage $battle.Roaming Join
 $ha=ReadStage $battle.Personal Host;$ja=ReadStage $battle.Personal Join
 if($ja.Native.Pills -eq $j.Native.Pills -and (Test-Path "$b/ui-notice-reference.json")){
  $s=Get-Content "$b/ui-notice-reference.json" -Raw|ConvertFrom-Json
  Require ($s.Lab -cmatch '^thelastgame-dual-[a-f0-9]+$') 'Invalid native inventory lab'
  $b="$m/build/$($s.Lab)/results"
  $h=ReadStage $s.BeforeLoot Host;$j=ReadStage $s.BeforeLoot Join;$ha=ReadStage $s.Personal Host;$ja=ReadStage $s.Personal Join
 }
 elseif($ja.Native.Pills -eq $j.Native.Pills -and (Test-Path "$b/personal-$($battle.Search)-Join-click-error.txt")){throw 'Missing evidence stage for executed personal search'}
 $ha.Native.Pills -eq $h.Native.Pills -and $ja.Native.Pills -eq $j.Native.Pills+2 -and $ha.Panel.Available -eq $h.Panel.Available -and $ja.Panel.Available -eq $j.Panel.Available
}
Test ScaledStash {
 $small=ReadStage $battle.Small Join;$restored=ReadStage $battle.Restored Join
 if($small.Native.Width -ne 1024 -and (Test-Path "$b/ui-notice-reference.json")){
  $s=Get-Content "$b/ui-notice-reference.json" -Raw|ConvertFrom-Json
  Require ($s.Lab -cmatch '^thelastgame-dual-[a-f0-9]+$') 'Invalid second viewport lab'
  $b="$m/build/$($s.Lab)/results";$small=ReadStage $s.Small Join
 }
 if($small.Native.Width -ne 1024 -or $small.Native.Height -ne 576){throw 'Missing evidence stage for second Unity backbuffer'}
 Require ($small.Battle.JoinPanel.Stash.Visible -and $restored.Native.Width -gt $small.Native.Width) 'Wrong scaled controls'
 $buttons=@($small.Battle.JoinPanel.Stash.Buttons);Require ($buttons.Count -ge 3) 'Missing scaled controls'
 !@($buttons|Where-Object {$_.X -lt 0 -or $_.X -ge 1024 -or $_.Y -lt 0 -or $_.Y -ge 576}).Count
}
Test JoinSkillPointer {
 $pointer=Get-Content "$b/ui-pointer.txt"
 $evidence=Get-ChildItem "$b/npc99-$($battle.Finished)-Join/battle101-gueststrike-*.json"|ForEach-Object{Get-Content $_.FullName -Raw|ConvertFrom-Json}
 $seen=@($evidence|Where-Object {$_.Stage -ceq 'action' -and $_.Choice -match '^attack:\d+:(40201|40202)$'})
 Require ($seen.Count -ge 1) 'No real submitted skill'
 foreach($v in $seen){
  Require (@($pointer|Where-Object {$_ -match ('"Control":"Choice_'+[regex]::Escape($v.Choice)+'"') -and $_ -match '\} \d+$'}).Count -ge 1) 'Missing delivered skill click'
 }
 @($pointer|Where-Object {$_ -match '"Control":"Confirm"' -and $_ -match '\} \d+$'}).Count -ge 1
}
Test SharedWinAndRoaming {
 $h=ReadStage $battle.Finished Host;$j=ReadStage $battle.Finished Join
 Test-UiSharedWin $b $battle.Finished $battle.Encounter
}
Test NativeCastAndDamage {
 $h=ReadStage $battle.After Host;$j=ReadStage $battle.After Join;$g=$h.Battle.ActionGate|ConvertFrom-Json
 $hits=@($g.History|Where-Object {$_.Encounter -eq $battle.Encounter -and $_.Actor -eq -1 -and $_.Choice -like 'attack:*'})
 Require ($hits.Count -ge 1) 'No authoritative native skill receipt'
 foreach($hit in $hits){
  Require ($hit.Target -eq 20841 -and $hit.Skill -in 40201,40202 -and $hit.SkillLevel -ge 1 -and $hit.NativeEpCost -gt 0 -and $hit.EPBefore-$hit.EPAfter -eq $hit.NativeEpCost -and $hit.HPBefore -gt $hit.HPAfter -and $hit.DamageEvents -gt 0 -and $hit.CastSkillPointer -gt 0) 'Native cast or native HP/EP unproven'
 }
 $trace=Get-Content "$b/npc99-$($battle.After)-Host/battle100.ndjson" -Encoding UTF8|ForEach-Object {$_|ConvertFrom-Json}
 $wins=@($trace|Where-Object {$_.pid -eq $h.PID -and $_.encounter -and [guid]$_.encounter -eq [guid]$battle.Encounter -and $_.kind -ceq 'battle-complete' -and $_.details -ceq 'Win'})
 $wins.Count -eq 1 -and (Test-UiSharedWin $b $battle.After $battle.Encounter)
}
$pass=($missing.Count -eq 0)
$noticeWitness=if(Test-Path "$b/ui-notice-reference.json"){Get-Content "$b/ui-notice-reference.json" -Raw|ConvertFrom-Json}
$nativeWitness=if(Test-Path "$b/ui-notice-nativeonly.json"){Get-Content "$b/ui-notice-nativeonly.json" -Raw|ConvertFrom-Json}
@{Status=if($pass){'PASS'}elseif($checks.Values -contains 'FAIL'){'FAIL'}else{'UNVERIFIED'};Checks=$checks;Missing=$missing.ToArray();
 NoticePhysicalShortcut=if($noticeWitness.NoticeInput -and $noticeWitness.NoticeGated){'PASS'}else{'UNVERIFIED'};NoticeNativeOpen=if($noticeWitness.NativeGate -or $nativeWitness.Status -ceq 'PASS'){'PASS'}else{'UNVERIFIED'}}|ConvertTo-Json -Depth 6|Set-Content "$b/ui-integration-verdict.json" -Encoding UTF8
if(!$pass){throw ($missing -join [Environment]::NewLine)}
'PASS two-client UI integration'
