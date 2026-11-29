$ErrorActionPreference='Stop'
$mod=Split-Path (Split-Path $PSScriptRoot)
$game=Join-Path (Split-Path $mod) 'test-install'
Add-Type -Path "$mod/character/research/InspectClip.cs"
Add-Type -Path "$PSScriptRoot/MapAssetIndex.cs"
$map=[MapAssetIndex]::new([HeroClipInspector]::new("$game/Wulin_Data/StreamingAssets/aa/StandaloneWindows64/map_assets_all.bundle"))
$tiles=@{}
foreach($go in $map.Entries.Values){
    if($go.cls -ne 1 -or $go.name -cne '_Block'){continue}
    $path=$map.PathOf($go.id)
    if($path -notmatch '^(Map_[0-9]+)/_Block$'){continue}
    $mapName=$Matches[1]
    $comp=@($go.components|ForEach-Object {$map.Entries[$_]}|Where-Object type -eq 8)
    if($comp.Count -ne 1 -or $tiles.ContainsKey($mapName)){throw "Ambiguous _Block $path"}
    $raw=$map.Raw($comp[0]); $n=[BitConverter]::ToInt32($raw,16)
    if($n -lt 0 -or 20+32*$n -gt $raw.Length){throw 'Tile count'}
    $cells=[Collections.Generic.HashSet[string]]::new()
    for($i=0;$i -lt $n;$i++){
        $off=20+32*$i; $x=[BitConverter]::ToInt32($raw,$off); $y=[BitConverter]::ToInt32($raw,$off+4)
        $z=[BitConverter]::ToInt32($raw,$off+8)
        [void]$cells.Add("$x,$y,$z")
    }
    $tiles[$mapName]=$cells
}
$writes=@(Import-Csv "$PSScriptRoot/scenario-door-writes.csv"|ForEach-Object Target)
$rows=foreach($d in (Import-Csv "$PSScriptRoot/map-doors.csv")){
    if($d.Block -ne '1' -or $d.ForceLock -ne '0' -or $d.OpenCondition -ne '0' -or $d.HiddenItems -ne '0' -or
        $d.StoryTag -or $d.Owner -ne '0' -or $d.Faction -ne '-1' -or $d.Npc -ne '0' -or $d.ClickType -ne '0' -or
        $d.Pass -notmatch '^/passPos/#49=1;.+/x=0;.+/y=0;.+/z=0$'){continue}
    $mapName=$d.Hierarchy.Split('/')[0]
    if(!$tiles.ContainsKey($mapName)){continue}
    [pscustomobject]@{Hierarchy=$d.Hierarchy;Grid=$d.Grid;Building=$d.BuildingSaveID;Door=$d.SaveID;Open=$d.Open;
        Type=$d.BuildingType;BlockTile=$tiles[$mapName].Contains($d.Grid);AnyScenarioDoorWriteSameBuildingNumber=($writes -contains $d.BuildingSaveID)}
}
$rows|Export-Csv "$PSScriptRoot/door-single-cell-baselines.csv" -Encoding UTF8 -NoTypeInformation
$rows|Where-Object {!$_.BlockTile -and !$_.AnyScenarioDoorWriteSameBuildingNumber}|Format-Table -AutoSize
