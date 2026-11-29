$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$bundles=(Resolve-Path "$mod/../test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64").Path
if((Get-FileHash -LiteralPath "$bundles/map_assets_all.bundle").Hash -ne '1529B488B3976FB219172967E14183FBAA08E98C8BF796FB522207B05138D180'){throw 'Bundle pin mismatch'}
Add-Type -Path "$mod/character/research/InspectClip.cs"
Add-Type -Path "$mod/interaction/research/MapAssetIndex.cs"
$m=[MapAssetIndex]::new([HeroClipInspector]::new("$bundles/map_assets_all.bundle"))
$rows=foreach($i in 0..($m.Types.Count-1)){
    if('HiddenItems' -notin $m.Types[$i].name){continue}
    foreach($e in $m.MapComponents($i,'Map_1400')){
        $go=$m.Entries[[BitConverter]::ToInt64($m.Raw($e),4)]
        $b=$m.Fields($e,@('SaveID','m_pos','HiddenItems','clickType','buildingType','OpenCondition','BelongNpcID','BelongNpcRelation','FactionID','StoryTag','isOwnerPerson','mCanBlock','blockwidth','blockheight','AddressablePathName'))
        [pscustomobject]@{
            Path=$m.PathOf($go.id);GameObjectID=$go.id.ToString();ComponentID=$e.id.ToString();SaveID=$b['/SaveID']
            OtherComponents=($go.components|ForEach-Object {$m.Entries[$_].type}) -join ','
            Grid="$($b['/m_pos/x']),$($b['/m_pos/y']),$($b['/m_pos/z'])"
            Width=$b['/blockwidth'];Height=$b['/blockheight'];Art=$b['/AddressablePathName'];BuildingType=$b['/buildingType'];ClickType=$b['/clickType'];Npc=$b['/BelongNpcID'];Faction=$b['/FactionID'];Owner=$b['/isOwnerPerson'];StoryTag=$b['/StoryTag']
            HiddenItems=($b.Keys|Where-Object {$_ -like '/HiddenItems/*'} |ForEach-Object {"$_=$($b[$_])"}) -join ';'
            Conditions=($b.Keys|Where-Object {$_ -like '/OpenCondition/*'} |ForEach-Object {"$_=$($b[$_])"}) -join ';'
        }
    }
}
$rows|Sort-Object SaveID|Export-Csv "$PSScriptRoot/forest-objects.csv" -NoTypeInformation -Encoding utf8
$selected=@($rows|Where-Object {$_.SaveID -eq '6'})
if($selected.Count -ne 1 -or $selected[0].Path -cne 'Map_1400/Building/guanmu2_34_5'){throw 'Ambiguous or unexpected forest target'}
$component=$m.Entries[[long]$selected[0].ComponentID]
$wanted=@($m.Types[$component.type]|Where-Object depth -eq 1|ForEach-Object name)
$fields=$m.Fields($component,$wanted)
$lines=@("GameObjectID=$($selected[0].GameObjectID) ComponentID=$($component.id) attachedTypes=$($selected[0].OtherComponents)"
    foreach($key in $fields.Keys|Sort-Object){"$key=$($fields[$key])"})
$lines|Set-Content "$PSScriptRoot/centipede-fields.txt" -Encoding utf8
$rows|Where-Object {$_.HiddenItems -notlike '/HiddenItems/#49=0'}|Format-List
