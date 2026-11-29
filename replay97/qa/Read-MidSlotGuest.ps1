param([Parameter(Mandatory)][string]$Slot,[ValidatePattern('^\d{3}$')][string]$Tag,[ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/SlotFiles.ps1"
$out='C:\HeroResults'
$stage=@(Select-String -LiteralPath "$out/replay97-stages.txt" -Pattern "^$Tag Mid ")
if($Role -cne 'Join' -or $stage.Count -ne 1){GetSlotMembers $Slot;return}
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or
   $Slot -ine 'C:\Users\HeroJoin\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0'){throw 'Unexpected partial-slot observation'}
$expected=@($SlotMembers)+@('SaveObjectRandomBattle.save')
$files=@(Get-ChildItem -LiteralPath $Slot -Force)
$main=@($files|Where-Object Name -cin $expected)
$extra=@($files|Where-Object Name -cnotin $expected)
if($main.Count -ne 16 -or (Compare-Object $main.Name $expected) -or @($files|Where-Object {
    $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $_.Length -gt 1MB
}).Count -or @($extra|Where-Object {$_.Name -cnotin @($expected|ForEach-Object {"$_.tmp"})}).Count){throw 'Unrecognized interrupted Save0'}
# A temporary file is evidence of interruption. Record it separately, without changing the slot.
$residue=@($extra|ForEach-Object {[pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash $_.FullName).Hash}})
@{Tag=$Tag;Role=$Role;Canonical=$main.Count;Total=$files.Count;Temporary=$residue}|ConvertTo-Json -Depth 4|
    Set-Content "$out/qa-$Tag-$Role/slot-residue.json"
$main
