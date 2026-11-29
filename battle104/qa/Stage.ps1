param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$PilotHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$c="$r/control"
$hash='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$r/results/events.txt") -or !(Test-Path "$c/await-product-pilot.flag")){throw 'A newly prepared UI lab is required'}
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Invalid lab isolation'}
$file=(Resolve-Path -LiteralPath $Pilot).Path;$asm=[Reflection.AssemblyName]::GetAssemblyName($file)
if((Get-FileHash $file).Hash -cne $PilotHash -or $asm.Name -cne 'HerosAdventureCoop.BattlePilot' -or $asm.Version -notin @([version]'0.10.1.0',[version]'0.10.2.0')){throw 'Incorrect BattlePilot build'}
$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if($cfg.Candidate -cne $hash -or (Get-FileHash "$c/npc99/HerosAdventureCoop.Diagnostics.dll").Hash -cne $hash){throw 'Incorrect combat core'}
& "$PSScriptRoot/Build-Observer.ps1"|Out-Host
$observer='HerosAdventureCoop.QA.NpcActions.dll'
Copy-Item -LiteralPath "$PSScriptRoot/bin/$observer" -Destination "$c/npc99/$observer"
Copy-Item -LiteralPath $file -Destination "$c/npc99/HerosAdventureCoop.BattlePilot.dll"
Copy-Item -LiteralPath "$m/battle100/qa/Guest-InstallPilot.ps1" -Destination $c
$cfg.Observer=(Get-FileHash "$c/npc99/$observer").Hash
foreach($n in 'npc99.json','qa98.json',"battle100-stage-$hash.json"){$cfg|ConvertTo-Json|Set-Content "$c/$n" -Encoding ASCII}
@{Candidate=$hash;Pilot=$PilotHash;Observer=$cfg.Observer}|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
$guestPath="$c/Guest-Npc99.ps1";$guest=[IO.File]::ReadAllText($guestPath);$anchor=' try{& "$PSScriptRoot/Guest-InspectTransport.ps1"'
if([regex]::Matches($guest,[regex]::Escape($anchor)).Count -ne 1){throw 'Guest collector contract changed'}
$copy=' if($Role -ceq ''Join''){Get-ChildItem ''C:/Users/HeroJoin/AppData/Local/HeroCoopQA99'' -Filter ''panel101-outcome-*'' -File -ErrorAction SilentlyContinue|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination "$dest/$($_.Name)"}}'
[IO.File]::WriteAllText($guestPath,$guest.Replace($anchor,$copy+[Environment]::NewLine+$anchor),[Text.UTF8Encoding]::new($true))
$guest=[IO.File]::ReadAllText($guestPath)
$guest=$guest.Replace('settle|install|duel','learn102|gueststrike|settle|install|duel').Replace("if(`$Action -in 'duel','consent'","if(`$Action -in 'learn102','gueststrike','duel','consent'")
$driver=' Get-ChildItem "$profile/AppData/Local/HeroCoopQA99" -Filter "battle101-*-$($proc.Id)-*" -File -ErrorAction SilentlyContinue|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination "$dest/$($_.Name)"}'
[IO.File]::WriteAllText($guestPath,$guest.Replace($anchor,$driver+[Environment]::NewLine+$anchor),[Text.UTF8Encoding]::new($true))
[IO.File]::WriteAllText("$c/learn104-fixture.flag",'40202/2, lab only')
[IO.File]::Delete("$c/await-product-pilot.flag")

