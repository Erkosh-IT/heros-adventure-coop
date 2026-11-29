param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][string]$Core)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
foreach($role in 'Host','Join'){
    $pin=Get-Content "$r/results/battle100-$role-$($Pilot.Substring(0,12))-installed.json" -Raw|ConvertFrom-Json
    if($pin.Pilot -cne $Pilot -or $pin.Candidate -cne $Core -or $pin.Role -cne $role){throw "Installed $role DLLs do not match this candidate"}
}
& "$PSScriptRoot/qa/Verify-Panel.ps1" -Run $r
