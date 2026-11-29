param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or !(Test-Path "$r/control/withdrawal-case-candidate.txt")){throw 'Unexpected replay lab'}
$p="$r/control/Recovery-Guest-Base.ps1"
$s=[IO.File]::ReadAllText($p)
$old='$slots=@(GetSlotMembers $slot |'
if(!$s.Contains($old)){throw 'Unknown generic readback'}
Copy-Item "$PSScriptRoot/Read-MidSlotGuest.ps1" "$r/control"
[IO.File]::WriteAllText($p,$s.Replace($old,'$slots=@(& "$PSScriptRoot/Read-MidSlotGuest.ps1" -Slot $slot -Tag $Tag -Role $Role |'),[Text.UTF8Encoding]::new($true))
