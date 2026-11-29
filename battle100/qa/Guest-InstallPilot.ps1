param([ValidateSet('Host','Join')][string]$Role,[string]$CandidateHash)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or (Get-Process Wulin -ErrorAction SilentlyContinue) -or
 @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Stopped test games in offline guest required'}
$pin=Get-Content "$PSScriptRoot/battle100-pilot.json" -Raw|ConvertFrom-Json
$be="C:\HeroDual\$Role\BepInEx";$name='HerosAdventureCoop.BattlePilot.dll'
if($pin.Candidate -cne $CandidateHash -or $pin.Pilot -cnotmatch '^[A-F0-9]{64}$' -or (Get-FileHash "$be/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $CandidateHash -or
 (Get-FileHash "$PSScriptRoot/npc99/$name").Hash -cne $pin.Pilot){throw 'Unexpected deployed pilot or base'}
$dest="$be/plugins/$name"
if(Test-Path $dest){
 $prior=(Get-FileHash $dest).Hash
 if($prior -cne $pin.Pilot){
   if($pin.PreviousPilot -cnotmatch '^[A-F0-9]{64}$' -or $prior -cne $pin.PreviousPilot){throw 'Unexpected prior pilot'}
   $backup="$dest.$($prior.Substring(0,12)).bak"
   if(Test-Path $backup){throw 'Previous pilot backup already exists'}
   [IO.File]::Copy("$PSScriptRoot/npc99/$name","$dest.new");[IO.File]::Replace("$dest.new",$dest,$backup)
 }
}else{[IO.File]::Copy("$PSScriptRoot/npc99/$name",$dest)}
$config="$be/config/local.herosadventure.coop.battlepilot.cfg"
if(Test-Path $config){
 $section=[regex]::Match([io.file]::ReadAllText($config),'(?ms)^\[Pilot\][^\r\n]*(.*?)(?=^\[|\z)').Groups[1].Value
 if($section -notmatch '(?m)^Enabled = true\s*$'){throw 'Existing role pilot is not opted in'}
}else{[IO.File]::WriteAllText($config,"[Pilot]`r`nEnabled = true`r`n",[Text.Encoding]::ASCII)}
$record=@{Role=$Role;Candidate=$CandidateHash;Pilot=(Get-FileHash $dest).Hash;Config=(Get-FileHash $config).Hash}|ConvertTo-Json
$record|Set-Content "C:\HeroResults\battle100-$Role-$($pin.Pilot.Substring(0,12))-installed.json" -Encoding UTF8
if(!(Test-Path "C:\HeroResults\battle100-$Role-installed.json")){$record|Set-Content "C:\HeroResults\battle100-$Role-installed.json" -Encoding UTF8}
