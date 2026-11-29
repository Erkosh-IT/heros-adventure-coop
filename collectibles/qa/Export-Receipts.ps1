param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke'){throw 'Guest only'}
$d="C:\HeroDual\$Role\BepInEx";$out=[IO.Directory]::CreateDirectory("C:\HeroResults\qa-$Tag-$Role").FullName
foreach($root in 'coop-pickup','coop-collectibles'){if(Test-Path "$d/$root"){foreach($file in Get-ChildItem "$d/$root" -File -Filter '*.json' -Recurse){
    $relative=$file.FullName.Substring($d.Length+1);$dest=Join-Path $out $relative
    [void][IO.Directory]::CreateDirectory((Split-Path $dest));Copy-Item -LiteralPath $file.FullName -Destination $dest
}}}
Get-ChildItem $d -File -Filter 'collectible-qa*'|Where-Object Extension -in '.png','.txt'|ForEach-Object{Copy-Item -LiteralPath $_.FullName -Destination $out}
$slot="C:\Users\Hero$Role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
. "$PSScriptRoot/SlotFiles.ps1"
@(GetSlotMembers $slot|ForEach-Object{[pscustomobject]@{File=$_.Name;SHA256=(Get-FileHash $_.FullName).Hash;ModifiedUtc=$_.LastWriteTimeUtc.ToString('o')}})|ConvertTo-Json|Set-Content "$out/slot.json"
