$ErrorActionPreference='Stop'
$mod=Split-Path (Split-Path $PSScriptRoot)
$bundle=Join-Path (Split-Path $mod) 'test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64/map_assets_all.bundle'
Add-Type -Path "$mod/character/research/InspectClip.cs"
Add-Type -Path "$PSScriptRoot/MapAssetIndex.cs"
$m=[MapAssetIndex]::new([HeroClipInspector]::new($bundle))
$r=foreach($i in 0..($m.Types.Count-1)){
    if('TargetMapID' -notin $m.Types[$i].name){continue}
    foreach($e in $m.OfType($i)){
        $own=[BitConverter]::ToInt64($m.Raw($e),4)
        $path=$m.PathOf($own)
        $f=$m.Fields($e,@('m_pos','SaveID','TargetMapID','TargetCellPos','isTriggerImmediate'))
        [pscustomobject]@{Map=$path.Split('/')[0];Path=$path;ID=$f['/SaveID'];Grid=("$($f['/m_pos/x']),$($f['/m_pos/y'])");Dest=$f['/TargetMapID'];Target=("$($f['/TargetCellPos/x']),$($f['/TargetCellPos/y'])");Immediate=$f['/isTriggerImmediate']}
    }
}
$r|Sort-Object Path|Export-Csv "$PSScriptRoot/map-routes.csv" -NoTypeInformation -Encoding UTF8
