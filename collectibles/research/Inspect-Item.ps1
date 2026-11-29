param([Parameter(Mandatory)][int]$ItemId)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$bundles=(Resolve-Path "$mod/../test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64").Path
if((Get-FileHash -LiteralPath "$bundles/config_assets_all.bundle").Hash -ne '6F79CEE68FB9EF282B6BE108242133B9C29C38E7B0016225E68A132CE76D22C4'){throw 'Bundle pin mismatch'}
$reader=[IO.File]::ReadAllText("$mod/character/research/InspectClip.cs")
Add-Type -TypeDefinition ($reader.Replace('HeroClipInspector','PickupRawInspector').Replace('new GZipStream(fs,CompressionMode.Decompress)','new BufferedStream(fs)'))
Add-Type -Path "$mod/interaction/research/MapAssetIndex.cs"
$config=[MapAssetIndex]::new([PickupRawInspector]::new("$bundles/config_assets_all.bundle"))
$loc=@($config.OfType(173))
if($loc.Count -ne 1){throw 'Ambiguous localization table'}
$data=$config.Raw($loc[0])
# Decode typed Odin Uid and adjacent UName. Arbitrary integer or icon-string hits are insufficient.
$item=@($config.OfType(221))
if($item.Count -ne 1){throw 'Ambiguous item table'}
$raw=$config.Raw($item[0])
$matches=@(for($p=0;($p=[Array]::IndexOf($raw,[byte]($ItemId -band 255),$p)) -ge 0;$p++){
    if($p -lt 12 -or $p+26 -gt $raw.Length -or [BitConverter]::ToInt32($raw,$p) -ne $ItemId){continue}
    if($raw[$p-12] -ne 0x17 -or $raw[$p-11] -ne 1 -or [BitConverter]::ToInt32($raw,$p-10) -ne 3 -or [Text.Encoding]::Unicode.GetString($raw,$p-6,6) -cne 'Uid'){continue}
    if($raw[$p+4] -ne 0x27 -or $raw[$p+5] -ne 1 -or [BitConverter]::ToInt32($raw,$p+6) -ne 5 -or [Text.Encoding]::Unicode.GetString($raw,$p+10,10) -cne 'UName'){continue}
    $n=[BitConverter]::ToInt32($raw,$p+21)
    if($raw[$p+20] -ne 1 -or $n -lt 1 -or $n -gt 100){throw 'Unexpected Odin name'}
    [pscustomobject]@{Offset=$p;ItemUid=$ItemId;UName=[Text.Encoding]::Unicode.GetString($raw,$p+25,2*$n)}
})
if($matches.Count -ne 1){throw 'Expected exactly one typed item definition'}
function OdinField([byte[]]$bytes,[int]$pos,[int]$tag,[string]$name){
    if($pos -lt 0 -or $pos+6+2*$name.Length -gt $bytes.Length -or $bytes[$pos] -ne $tag -or
        $bytes[$pos+1] -ne 1 -or [BitConverter]::ToInt32($bytes,$pos+2) -ne $name.Length -or
        [Text.Encoding]::Unicode.GetString($bytes,$pos+6,2*$name.Length) -cne $name){return -1}
    $pos+6+2*$name.Length
}
$row=$matches[0]
$asset=OdinField $raw ($row.Offset+25+2*$row.UName.Length) 0x27 'AssetPath'
if($asset -lt 0 -or $raw[$asset] -ne 1){throw 'Expected item AssetPath'}
$rarityAt=OdinField $raw ($asset+5+2*[BitConverter]::ToInt32($raw,$asset+1)) 0x17 'Rarity'
if($rarityAt -lt 0){throw 'Expected item Rarity'}
$rarity=[BitConverter]::ToInt32($raw,$rarityAt)
$tables=@($config.OfType(185))
if($tables.Count -ne 1){throw 'Ambiguous item rarity table'}
$stats=$config.Raw($tables[0])
$levels=@(for($i=0;$i -lt $stats.Length-10;$i++){
    $value=OdinField $stats $i 0x17 'Uid'
    if($value -ge 0){$level=[BitConverter]::ToInt32($stats,$value)}
    $value=OdinField $stats $i 0x17 'AbilityExpForPickUp'
    if($value -ge 0){[pscustomobject]@{Level=$level;Offset=$i;XP=[BitConverter]::ToInt32($stats,$value)}}
})
$matchingLevel=@($levels|Where-Object Level -eq $rarity)
if($matchingLevel.Count -ne 1){throw 'Ambiguous rarity for pickup'}
$meta="$mod/../offline-inspector/output/ModShare.Runtime.dll"
Add-Type -Path "$mod/../test-install/BepInEx/core/Mono.Cecil.dll"
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($meta)
$def=$assembly.MainModule.GetType('GameData.ItemRarityData').Fields|Where-Object Name -eq 'AbilityExpForPickUp'
$offset=($def.CustomAttributes|Where-Object {$_.AttributeType.Name -eq 'FieldOffsetAttribute'}).Fields[0].Argument.Value
$xpLines=@("ItemData.Uid=$ItemId Rarity=$rarity rarityValueOffset=$rarityAt"
    "ItemRarityDataScriptObject pathID=$($tables[0].id)"
    "GameData.ItemRarityData.AbilityExpForPickUp metadata offset=$offset"
    foreach($level in $levels){"Rarity=$($level.Level) namedFieldOffset=$($level.Offset) AbilityExpForPickUp=$($level.XP)"})
$xpLines|Set-Content "$PSScriptRoot/item-$ItemId-xp.txt" -Encoding utf8
$lines=@("ItemDataScriptObject pathID=$($item[0].id) uidOffset=$($matches[0].Offset) Uid=$($matches[0].ItemUid) UName=$($matches[0].UName)"
    "LocDataScriptObject pathID=$($loc[0].id)"
    [MapAssetIndex]::LocNames($data,"ItemName_$($matches[0].UName)")
    [MapAssetIndex]::LocNames($data,'MapName_1400')
    [MapAssetIndex]::LocNames($data,'WMapName_1400'))
$lines|Set-Content "$PSScriptRoot/item-$ItemId-names.txt" -Encoding utf8
$lines
