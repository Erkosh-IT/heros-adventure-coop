param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Release)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
$c="$r/control"
$rel=(Resolve-Path $Release).Path
$pin=(Get-Content "$rel/build.json" -Raw|ConvertFrom-Json).SHA256
if([Reflection.AssemblyName]::GetAssemblyName("$rel/HerosAdventureCoop.Diagnostics.dll").Version -ne [version]'0.9.7.0' -or
    (Get-FileHash "$rel/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin){throw 'Not a verified 0.9.7 candidate archive'}
& "$mod/withdrawal/qa/Stage-Upgrade.ps1" -Run $r -Release $rel
[void](& "$mod/withdrawal/qa/cases/Stage-Cases.ps1" -Run $r)
& "$PSScriptRoot/Enable-SingleJoinNavigator.ps1" -Run $r
& "$PSScriptRoot/Stage-SeedExport.ps1" -Run $r
& "$PSScriptRoot/Stage-MidReadback.ps1" -Run $r
# Keep the established guest command schema. Only the game assembly and QA request adapter have new versions.
$adapter='HerosAdventureCoop.QA.TransferInput.dll'
$hash='1FCDCC6F0C490934C987ADD4EB156E2D1143AB3F388826B7D5FDC995F1F33BCB'
if(!(Test-Path "$PSScriptRoot/input/bin/$adapter")){[void](& "$PSScriptRoot/input/Build.ps1")}
if((Get-FileHash "$PSScriptRoot/input/bin/$adapter").Hash -cne $hash){throw 'Unexpected QA request adapter'}
function Replace-GuestLiteral($name,$old,$new){
    $path=Join-Path $c $name
    $s=[IO.File]::ReadAllText($path)
    if(!$s.Contains($old)){throw "Expected literal absent in $name"}
    [IO.File]::WriteAllText($path,$s.Replace($old,$new),[Text.UTF8Encoding]::new($true))
}
Replace-GuestLiteral 'Upgrade-Guest.ps1' "'0.9.6.0'" "'0.9.7.0'"
Replace-GuestLiteral 'Upgrade-Guest.ps1' 'CCAC119EB20C7091E4E22D0FF9EF68666C31DCAED2F7B494C814837AF62921C1' (Get-Content "$c/withdrawal-cases.sha256" -Raw).Trim()
Replace-GuestLiteral 'Invoke-TransferGuest.ps1' '30486BFED4C4B01A3C86D39316A1087008C226020AD1B24905B2126990F213B0' $hash
Copy-Item "$PSScriptRoot/input/bin/$adapter" "$c/$adapter" -Force
'0.9.7'|Set-Content "$r/qa97-staged.txt"
