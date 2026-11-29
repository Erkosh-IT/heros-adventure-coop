param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$SHA256,[ValidatePattern('^\d{3}$')][string]$StoppedAt)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$c="$r/control";$b="$r/results"
[xml]$xml=Get-Content "$r/Dual.wsb" -Raw
if((Split-Path $r) -cne "$m\build" -or $xml.Configuration.Networking -cne 'Disable' -or $xml.Configuration.ClipboardRedirection -cne 'Disable' -or (Test-Path "$b/done.txt")){throw 'Expected running, isolated private lab'}
$name='HerosAdventureCoop.BattlePilot.dll';$file=(Resolve-Path $Pilot).Path
if((Get-FileHash $file).Hash -cne $SHA256 -or [Reflection.AssemblyName]::GetAssemblyName($file).Version -ne [version]'0.10.3.0'){throw 'Incorrect 0.10.3 product'}
$old=Get-Content "$c/battle100-pilot.json" -Raw|ConvertFrom-Json
if((Get-FileHash "$c/npc99/$name").Hash -cne $old.Pilot){throw 'Unknown existing pilot'}
if($StoppedAt){
 $latest=Get-ChildItem "$r/commands" -Filter '???.txt' -File|Sort-Object Name|Select-Object -Last 1
 if($latest.BaseName -ne $StoppedAt -or (Get-Content "$b/$StoppedAt.status" -Raw).Trim() -cne 'OK' -or
    ((Get-Content $latest.FullName) -join ',') -cne 'Host close,Join close'){throw 'Both games must have just closed normally'}
}else{$null=& "$m/battle102/qa/Send102.ps1" -Run $r -Lines 'Host close,Join close' -Wait}
& "$m/battle102/qa/Enable-PairedLoad.ps1" -Run $r
$guest="$c/Guest-Npc99.ps1"
$text=[IO.File]::ReadAllText($guest)
if(!$text.Contains('twophysician')){
 foreach($pair in @(@('pair|twoloadshop','enter_20507|pair|twophysician|twoloadshop'),@("'pair','twoloadshop'","'pair','twophysician','twoloadshop'"),@("if(`$Action -ceq 'twoloadshop')","if(`$Action -ceq 'twophysician'){'enter_20507'}elseif(`$Action -ceq 'twoloadshop')"))){
  if([regex]::Matches($text,[regex]::Escape($pair[0])).Count -ne 1){throw 'Paired physician adapter changed'}
  $text=$text.Replace($pair[0],$pair[1])
 }
 [IO.File]::WriteAllText($guest,$text,[Text.UTF8Encoding]::new($true))
}
& "$PSScriptRoot/Build-Observer.ps1"|Out-Null
$cfg=Get-Content "$c/npc99.json" -Raw|ConvertFrom-Json
if($cfg.Candidate -cne $old.Candidate -or (Get-FileHash "$c/npc99/HerosAdventureCoop.Diagnostics.dll").Hash -cne $old.Candidate){throw 'Core changed'}
$backup=[IO.Directory]::CreateDirectory("$r/prototypes/$($old.Pilot)-$($old.Observer)").FullName
$obs='HerosAdventureCoop.QA.NpcActions.dll'
foreach($n in $name,$obs){if(!(Test-Path "$backup/$n")){[IO.File]::Copy("$c/npc99/$n","$backup/$n")}}
[IO.File]::Copy($file,"$c/npc99/$name",$true)
[IO.File]::Copy("$PSScriptRoot/bin/$obs","$c/npc99/$obs",$true)
$cfg.Observer=(Get-FileHash "$c/npc99/$obs").Hash
foreach($n in 'npc99.json','qa98.json'){$cfg|ConvertTo-Json|Set-Content "$c/$n" -Encoding ASCII}
@{Candidate=$cfg.Candidate;Pilot=$SHA256;PreviousPilot=$old.Pilot;Observer=$cfg.Observer}|ConvertTo-Json|Set-Content "$c/battle100-pilot.json" -Encoding ASCII
& "$m/battle102/qa/Send102.ps1" -Run $r -Lines 'Host npc99 install' -Wait

