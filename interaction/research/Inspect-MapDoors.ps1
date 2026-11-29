$ErrorActionPreference='Stop'
$mod=Split-Path (Split-Path $PSScriptRoot)
$bundle=Join-Path (Split-Path $mod) 'test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64/map_assets_all.bundle'
Add-Type -Path "$mod/character/research/InspectClip.cs"
Add-Type -Path "$PSScriptRoot/MapAssetIndex.cs"
$m=[MapAssetIndex]::new([HeroClipInspector]::new($bundle))
$results=foreach($i in 0..($m.Types.Count-1)){
    $names=@($m.Types[$i]|Where-Object depth -eq 1|ForEach-Object name)
    if('ForceLockState' -notin $names -or 'passPos' -notin $names){continue}
    foreach($e in $m.OfType($i)){
        $own=[BitConverter]::ToInt64($m.Raw($e),4)
        $p=$m.PathOf($own)
        $fields=$m.Fields($e,@('SaveID','bOpen','passPos','ForceLockState'))
        $k=$fields.Keys|Where-Object {$_ -like '/passPos*'}
        $component=@($m.Entries[$own].components|ForEach-Object {$m.Entries[$_]}|Where-Object {$_.cls -eq 114 -and 'buildingType' -in $m.Types[$_.type].name})
        if($component.Count -ne 1){throw "Expected one co-located BuildingObject: $p"}
        $b=$m.Fields($component[0],@('SaveID','m_pos','FactionID','FactionRelation','isOwnerPerson','BelongNpcID','BelongNpcRelation','mCanBlock','clickType','OpenCondition','HiddenItems','buildingType','StoryTag'))
        [pscustomobject]@{
            Hierarchy=$p
            PathID=$e.id.ToString()
            SaveID=$fields['/SaveID']
            Open=$fields['/bOpen']
            ForceLock=$fields['/ForceLockState']
            Pass=($k|ForEach-Object {"$_=$($fields[$_])"}) -join ';'
            AttachedTypes=($m.Entries[$own].components|ForEach-Object {$m.Entries[$_].type}) -join ','
            BuildingSaveID=$b['/SaveID'];Grid=("$($b['/m_pos/x']),$($b['/m_pos/y']),$($b['/m_pos/z'])")
            BuildingType=$b['/buildingType'];ClickType=$b['/clickType'];Block=$b['/mCanBlock']
            Npc=$b['/BelongNpcID'];Owner=$b['/isOwnerPerson'];Faction=$b['/FactionID']
            HiddenItems=$b['/HiddenItems/#49'];StoryTag=$b['/StoryTag']
            OpenCondition=$b['/OpenCondition/#49']
            Conditions=($b.Keys|Where-Object {$_ -like '/OpenCondition/*'}|ForEach-Object {"$_=$($b[$_])"}) -join ';'
        }
    }
}
$results|Sort-Object Hierarchy|Export-Csv "$PSScriptRoot/map-doors.csv" -NoTypeInformation -Encoding UTF8
