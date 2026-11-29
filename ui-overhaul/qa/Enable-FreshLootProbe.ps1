param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$m=(Resolve-Path "$PSScriptRoot/../..").Path;$c="$r/control"
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$r/results/events.txt") -or !(Test-Path "$c/ui-pins.json")){throw 'Unstarted staged UI lab only'}
$pin='31DCF871151F50E939DC974D3050ED4146EB1BE68A49436ED75EC072622511E3'
$name='HerosAdventureCoop.QA.PersonalLootBot.dll'
if((Get-FileHash "$c/$name").Hash -cne $pin){throw 'Wrong existing native QA helper'}
$s=@'
if($Role -ceq 'Join'){
 $loot='HerosAdventureCoop.QA.PersonalLootBot.dll'
 $expected='31DCF871151F50E939DC974D3050ED4146EB1BE68A49436ED75EC072622511E3'
 if((Get-FileHash "$PSScriptRoot/$loot").Hash -cne $expected){throw 'Unexpected disposable personal loot probe'}
 if(!(Test-Path "$be/plugins/$loot")){[IO.File]::Copy("$PSScriptRoot/$loot","$be/plugins/$loot")}
 if((Get-FileHash "$be/plugins/$loot").Hash -cne $expected){throw 'Wrong personal loot probe install'}
}
'@
$installer="$c/Guest-InstallPilot.ps1"
if(![IO.File]::ReadAllText($installer).Contains('Unexpected disposable personal loot probe')){Add-Content $installer $s}
