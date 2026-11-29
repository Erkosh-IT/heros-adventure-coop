$ErrorActionPreference='Stop'
$mod=Split-Path (Split-Path $PSScriptRoot)
$dir=Join-Path (Split-Path $mod) 'test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64'
$reader=[IO.File]::ReadAllText("$mod/character/research/InspectClip.cs")
# This bundle is raw UnityFS rather than the GZip transport on the map bundle.
# The format decoder and bounds checks below the wrapper are identical.
Add-Type -TypeDefinition ($reader.Replace('HeroClipInspector','HeroRawInspector').Replace('new GZipStream(fs,CompressionMode.Decompress)','new BufferedStream(fs)'))
Add-Type -Path "$PSScriptRoot/MapAssetIndex.cs"
$m=[MapAssetIndex]::new([HeroRawInspector]::new("$dir/config_assets_all.bundle"))
function NameOf($entry){
    $h=$m.Header($entry,320)
    $n=[BitConverter]::ToInt32($h,28)
    if($n -lt 0 -or $n+32 -gt $h.Length){throw 'Unexpected Unity object name'}
    [Text.Encoding]::UTF8.GetString($h,32,$n)
}
$doors=foreach($e in $m.OfType(64)){
    $v=$m.Fields($e,@('graph','buildingSaveID','isOn','isForceLock'))
    $gid=[long]$v['/graph/m_PathID'];$graph=$m.Entries[$gid]
    [pscustomobject]@{Graph=(NameOf $graph);GraphID=$gid.ToString();Node=$e.id.ToString();Target=$v['/buildingSaveID'];Open=$v['/isOn'];ForceLock=$v['/isForceLock']}
}
$doors | Sort-Object Graph,Target | Export-Csv "$PSScriptRoot/scenario-door-writes.csv" -NoTypeInformation -Encoding UTF8
$mapIDs=@(1100,1105,5041,2157,10010,10020,2158,2159)
$relevant=foreach($idx in 13,21,33,48,68,105){
    foreach($e in $m.OfType($idx)){
        $v=$m.Fields($e,@('graph','mapID','targetMap','TagID','moveWorldTag','TotalMap','TotalMapID','WorldMapID','AreaID','Negate','areaString','isShow','mode'))
        if(!@($v.Keys|Where-Object {$_ -in '/mapID','/targetMap','/TotalMapID','/WorldMapID','/AreaID' -and $mapIDs -contains $v[$_]}).Count){continue}
        $gid=[long]$v['/graph/m_PathID'];$graph=$m.Entries[$gid]
        [pscustomobject]@{Graph=(NameOf $graph);GraphID=$gid.ToString();Node=$e.id.ToString();Type=$idx;Fields=(($v.Keys|Where-Object {$_ -notlike '/graph/*'}|ForEach-Object {"$_=$($v[$_])"}) -join ';')}
    }
}
$relevant | Sort-Object Graph,Type | Export-Csv "$PSScriptRoot/scenario-map-references.csv" -NoTypeInformation -Encoding UTF8
$writes=foreach($idx in 62,64,65,72,82,138,154){
    foreach($e in $m.OfType($idx)){
        $v=$m.Fields($e,@('graph','SaveID','miscSaveID','boxSaveID','buildingSaveID','tagID','pos'))
        $gid=[long]$v['/graph/m_PathID'];$graph=$m.Entries[$gid]
        [pscustomobject]@{Graph=(NameOf $graph);Node=$e.id.ToString();Type=$idx;Values=(($v.Keys|Where-Object {$_ -notlike '/graph/*'}|ForEach-Object {"$_=$($v[$_])"}) -join ';')}
    }
}
$writes|Sort-Object Graph,Type|Export-Csv "$PSScriptRoot/scenario-object-references.csv" -NoTypeInformation -Encoding UTF8
