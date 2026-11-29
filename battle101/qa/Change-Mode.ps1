param([Parameter(Mandatory)][string]$Run,[ValidateSet('Single','Coop')][string]$Mode,
      [string]$Pilot,[ValidatePattern('^[A-F0-9]{64}$')][string]$PilotHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$c="$r/control";$b="$r/results"
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$b/done.txt")){throw 'Expected active private lab'}
[xml]$xml=Get-Content "$r/Dual.wsb" -Raw
if($xml.Configuration.Networking -cne 'Disable' -or $xml.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Wrong guest isolation'}
$old=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json
$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if($old.Candidate -cne $cfg.Candidate -or (Get-FileHash "$c/npc99/HerosAdventureCoop.BattlePilot.dll").Hash -cne $old.Pilot){throw 'Staged prototype changed'}
if($Mode -ceq 'Coop' -and !$Pilot){throw 'Explicit next candidate required'}
if($Pilot){
 $file=(Resolve-Path $Pilot).Path;$asm=[Reflection.AssemblyName]::GetAssemblyName($file)
 if($asm.Name -cne 'HerosAdventureCoop.BattlePilot' -or $asm.Version -ne [version]'0.10.1.0' -or (Get-FileHash $file).Hash -cne $PilotHash){throw 'Invalid successor'}
}else{$PilotHash=$old.Pilot}
& "$PSScriptRoot/Build-Observer.ps1"|Out-Host
$observer='HerosAdventureCoop.QA.NpcActions.dll'
$archive=[IO.Directory]::CreateDirectory("$r/prototypes/$($old.Pilot.Substring(0,12))-$($old.Observer.Substring(0,8))").FullName
foreach($name in 'HerosAdventureCoop.BattlePilot.dll',$observer){
 if(!(Test-Path "$archive/$name")){[IO.File]::Copy("$c/npc99/$name","$archive/$name")}
}
if($Pilot){Copy-Item $file "$c/npc99/HerosAdventureCoop.BattlePilot.dll" -Force}
Copy-Item "$PSScriptRoot/bin/$observer" "$c/npc99/$observer" -Force
$cfg.Observer=(Get-FileHash "$c/npc99/$observer").Hash
foreach($n in 'npc99.json','qa98.json'){$cfg|ConvertTo-Json|Set-Content "$c/$n" -Encoding ASCII}
@{Candidate=$cfg.Candidate;Pilot=$PilotHash;PreviousPilot=$old.Pilot;Observer=$cfg.Observer}|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
$guestPath="$c/Guest-Npc99.ps1"
$guest=[IO.File]::ReadAllText($guestPath)
if(!$guest.Contains('battle101-single-role')){
 $a='if(Test-Path "$PSScriptRoot/battle100-pilot.json"){& "$PSScriptRoot/Guest-InstallPilot.ps1" -Role $s -CandidateHash $cfg.Candidate}'
 $new=@'
      # battle101-single-role
      $pilotConfig="C:\HeroDual\$s\BepInEx\config\local.herosadventure.coop.battlepilot.cfg"
      $backup="$pilotConfig.battle101-single-backup"
      if(Test-Path $backup){[IO.File]::Copy($backup,$pilotConfig,$true)}
      if(Test-Path "$PSScriptRoot/battle100-pilot.json"){& "$PSScriptRoot/Guest-InstallPilot.ps1" -Role $s -CandidateHash $cfg.Candidate}
      if(Test-Path "$PSScriptRoot/battle101-single.flag"){
        $text=[IO.File]::ReadAllText($pilotConfig);$match='(?m)^(Enabled = )true[ \t]*'
        if([regex]::Matches($text,$match).Count -ne 1){throw 'Unexpected pilot config'}
        if(!(Test-Path $backup)){[IO.File]::Copy($pilotConfig,$backup)}
        [IO.File]::WriteAllText($pilotConfig,[regex]::Replace($text,$match,'${1}false'),[Text.Encoding]::ASCII)
      }
'@
 if([regex]::Matches($guest,[regex]::Escape($a)).Count -ne 1){throw 'Install contract differs'}
 [IO.File]::WriteAllText($guestPath,$guest.Replace($a,$new),[Text.UTF8Encoding]::new($true))
}
if($Mode -ceq 'Single'){[IO.File]::WriteAllText("$c/battle101-single.flag",$cfg.Candidate)}else{[IO.File]::Delete("$c/battle101-single.flag")}
if($Mode -ceq 'Coop'){
 $guest=[IO.File]::ReadAllText($guestPath)
 if(!$guest.Contains('gueststrike|hoststrike|bothstrike')){
    $guest=$guest.Replace('settle|install|duel','residents|gueststrike|hoststrike|bothstrike|settle|install|duel')
    $guest=$guest.Replace("if(`$Action -in 'duel','consent'","if(`$Action -in 'residents','gueststrike','hoststrike','bothstrike','duel','consent'")
    $marker=' try{& "$PSScriptRoot/Guest-InspectTransport.ps1"'
    $copy=' Get-ChildItem "$profile/AppData/Local/HeroCoopQA99" -Filter "battle101-*-$($proc.Id)-*" -File -ErrorAction SilentlyContinue|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination "$dest/$($_.Name)"}'
    if([regex]::Matches($guest,[regex]::Escape($marker)).Count -ne 1){throw 'Guest collector contract differs'}
    [IO.File]::WriteAllText($guestPath,$guest.Replace($marker,$copy+[Environment]::NewLine+$marker),[Text.UTF8Encoding]::new($true))
 }
 $send=[IO.File]::ReadAllText("$m/battle100/qa/Send100.ps1").Replace('settle|duel|consent','residents|gueststrike|hoststrike|bothstrike|settle|duel|consent')
 $guest=[IO.File]::ReadAllText($guestPath)
 if(!$guest.Contains('twophysician')){
   $guest=$guest.Replace('pair|twoshop|twotravel','pair|twophysician|enter_20507|twoshop|twotravel').Replace("'pair','twoshop','twotravel'","'pair','twophysician','twoshop','twotravel'").Replace("if(`$Action -ceq 'twoshop'){'enter_20310'}","if(`$Action -ceq 'twophysician'){'enter_20507'}elseif(`$Action -ceq 'twoshop'){'enter_20310'}")
   [IO.File]::WriteAllText($guestPath,$guest,[Text.UTF8Encoding]::new($true))
 }
 $send=$send.Replace('pair|twoshop|twotravel','pair|twophysician|twoshop|twotravel')
 $guest=[IO.File]::ReadAllText($guestPath)
 if(!$guest.Contains('twomanor')){
   $guest=$guest.Replace('pair|twophysician|enter_20507','pair|twomanor|enter_2250|twophysician|enter_20507').Replace("'pair','twophysician'","'pair','twomanor','twophysician'").Replace("if(`$Action -ceq 'twophysician'){'enter_20507'}","if(`$Action -ceq 'twomanor'){'enter_2250'}elseif(`$Action -ceq 'twophysician'){'enter_20507'}")
   [IO.File]::WriteAllText($guestPath,$guest,[Text.UTF8Encoding]::new($true))
 }
 $send=$send.Replace('pair|twophysician|twoshop','pair|twomanor|twophysician|enter_20507|enter_2250|twoshop')
 $send=$send.Replace('foreach($line in ($Lines -split', '$Lines=& "$PSScriptRoot/Resolve-DuelInput.ps1" -Run $r -Command $Lines'+[Environment]::NewLine+'foreach($line in ($Lines -split')
 [IO.File]::WriteAllText("$PSScriptRoot/Send101.ps1",$send,[Text.UTF8Encoding]::new($true))
}
& "$m/battle100/qa/Send100.ps1" -Run $r -Lines 'Host npc99 install' -Wait
