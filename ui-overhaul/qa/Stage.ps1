param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$Views,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$GameUi,[ValidateSet('candidate','narrow-candidate','new-narrow-candidate')][string]$ProductDirectory='candidate')
$ErrorActionPreference='Stop'
$q=$PSScriptRoot;$m=(Resolve-Path "$q/../..").Path;$r=(Resolve-Path $Run).Path;$c="$r/control"
$pilot='2857FC8E3ED15E996AFD1D1EFA994EFB1619C3F37865BCFEE530C3C2339918A1'
$products=[ordered]@{'HerosAdventureCoop.Views.dll'=$Views;'HerosAdventureCoop.GameUi.dll'=$GameUi}
$productRoot="$m/build/ui-overhaul/$ProductDirectory"
foreach($name in $products.Keys){if((Get-FileHash "$productRoot/$name").Hash -cne $products[$name]){throw "Wrong $name"}}
$donor=[IO.File]::ReadAllText("$m/battle104/qa/Stage.ps1")
$donor=$donor.Replace('$m=(Resolve-Path "$PSScriptRoot/../..").Path',('$m='''+$m+'''')).Replace('@([version]''0.10.1.0'',[version]''0.10.2.0'')','@([version]''0.10.4.0'')').Replace('$PSScriptRoot/Build-Observer.ps1',"$q/Build-Observer.ps1").Replace('$PSScriptRoot/bin',"$q/bin")
$gen=[IO.Directory]::CreateDirectory("$q/gen").FullName
[IO.File]::WriteAllText("$gen/StageUi.ps1",$donor)
& "$gen/StageUi.ps1" -Run $r -Pilot "$m/build/battle-0.10.4-2857fc8e/HerosAdventureCoop.BattlePilot.dll" -PilotHash $pilot
foreach($name in $products.Keys){Copy-Item "$productRoot/$name" "$c/npc99/$name"}
$products|ConvertTo-Json|Set-Content "$c/ui-pins.json" -Encoding ASCII
& "$q/Enable-Pointer.ps1" -Run $r
Copy-Item "$q/Guest-Pointer.ps1" $c
$install=@'
$ui=Get-Content "$PSScriptRoot/ui-pins.json" -Raw|ConvertFrom-Json
foreach($name in 'HerosAdventureCoop.Views.dll','HerosAdventureCoop.GameUi.dll'){
 $src="$PSScriptRoot/npc99/$name";$target="$be/plugins/$name"
 if((Get-FileHash $src).Hash -cne $ui.$name){throw "Bad UI stage: $name"}
 if(!(Test-Path $target)){[IO.File]::Copy($src,$target)}
 if((Get-FileHash $target).Hash -cne $ui.$name){throw "Bad UI install: $name"}
}
$ui|ConvertTo-Json|Set-Content "C:\HeroResults\gameui-installed-$Role.json"
if($Role -ceq 'Join' -and !(Test-Path 'C:\HeroResults\ui-pointer-started.txt')){
 $watch=Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Guest-Pointer.ps1'
 $watch.Id|Set-Content 'C:\HeroResults\ui-pointer-started.txt'
}
'@
Add-Content -LiteralPath "$c/Guest-InstallPilot.ps1" -Value $install
$path="$c/Guest-Npc99.ps1";$guest=[IO.File]::ReadAllText($path)
$guest=$guest.Replace('pair|twoshop','enter_20507|pair|twophysician|twoshop').Replace("'pair','twoshop'","'pair','twophysician','twoshop'").Replace("if(`$Action -ceq 'twoshop')","if(`$Action -ceq 'twophysician'){'enter_20507'}elseif(`$Action -ceq 'twoshop')")
[IO.File]::WriteAllText($path,$guest,[Text.UTF8Encoding]::new($true))
