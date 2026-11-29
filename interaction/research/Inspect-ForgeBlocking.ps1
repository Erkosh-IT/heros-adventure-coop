$ErrorActionPreference = 'Stop'
$mod = Split-Path (Split-Path $PSScriptRoot)
$bundle = Join-Path (Split-Path $mod) 'test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64/map_assets_all.bundle'
Add-Type -Path "$mod/character/research/InspectClip.cs"
Add-Type -Path "$PSScriptRoot/MapAssetIndex.cs"
$map = [MapAssetIndex]::new([HeroClipInspector]::new($bundle))
$entry = $map.Entries[[long]8163960155225790583]
$raw = $map.Raw($entry)
$path = $map.PathOf([BitConverter]::ToInt64($raw,4))
if ($path -ne 'Map_1100/_Block' -or $entry.type -ne 8) { throw "Unexpected tilemap $path" }
$tileElement = @($map.Types[8] | Where-Object { $_.depth -eq 3 -and $_.name -eq '#106' })[0]
if ($tileElement.size -ne 32) { throw 'Unexpected Tilemap tile element size' }
$count = [BitConverter]::ToInt32($raw,16)
if ($count -lt 0 -or 20 + 32 * $count -gt $raw.Length) { throw 'Unexpected tile count' }
$region = @{}
for ($i = 0; $i -lt $count; $i++) {
    $offset = 20 + 32 * $i
    $x = [BitConverter]::ToInt32($raw,$offset)
    $y = [BitConverter]::ToInt32($raw,$offset+4)
    $z = [BitConverter]::ToInt32($raw,$offset+8)
    if ($x -ge 21 -and $x -le 25 -and $y -ge 23 -and $y -le 27 -and $z -eq 0) {
        $region["$x,$y"] = [BitConverter]::ToInt32($raw,$offset+12)
    }
}
$lines = @("$path tiles=$count pathID=$($entry.id) area=21..25,23..27,0")
foreach ($y in 23..27) {
    foreach ($x in 21..25) {
        $key = "$x,$y"
        $lines += "cell=($key,0) authoredBlockTile=$($region.ContainsKey($key)) tileIndex=$($region[$key])"
    }
}
foreach ($component in $map.MapComponents(4,'Map_1100')) {
    $fields = $map.Fields($component,@('SaveID','m_pos','mCanBlock','blockwidth','blockheight','passPos','buildingType'))
    $x=[int]$fields['/m_pos/x']; $y=[int]$fields['/m_pos/y']
    $w=[int]$fields['/blockwidth']; $h=[int]$fields['/blockheight']
    if ([Math]::Abs(23-$x) -le $w+1 -and [Math]::Abs(25-$y) -le $h+1) {
        $object = $map.PathOf([BitConverter]::ToInt64($map.Raw($component),4))
        $lines += "$object xy=$x,$y size=$w,$h canBlock=$($fields['/mCanBlock']) save=$($fields['/SaveID']) type=$($fields['/buildingType']) pass=$($fields['/passPos/#49'])"
    }
}
$lines | Set-Content "$PSScriptRoot/forge-block-cells.txt" -Encoding UTF8
$lines
