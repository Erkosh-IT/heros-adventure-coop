$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$bundles=(Resolve-Path "$mod/../test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64").Path
if((Get-FileHash -LiteralPath "$bundles/config_assets_all.bundle").Hash -ne '6F79CEE68FB9EF282B6BE108242133B9C29C38E7B0016225E68A132CE76D22C4'){throw 'Bundle pin mismatch'}
$reader=[IO.File]::ReadAllText("$mod/character/research/InspectClip.cs")
Add-Type -TypeDefinition ($reader.Replace('HeroClipInspector','PickupRawInspector').Replace('new GZipStream(fs,CompressionMode.Decompress)','new BufferedStream(fs)'))
Add-Type -Path "$mod/interaction/research/MapAssetIndex.cs"
$config=[MapAssetIndex]::new([PickupRawInspector]::new("$bundles/config_assets_all.bundle"))
function ScenarioName($graph){
    $h=$config.Header($graph,512)
    $n=[BitConverter]::ToInt32($h,28)
    if($n -lt 1 -or $n+32 -gt $h.Length){throw 'Invalid scenario name'}
    [Text.Encoding]::UTF8.GetString($h,32,$n)
}
$all=foreach($t in 16,26,33,35,38,65){
    foreach($e in $config.OfType($t)){
        $v=$config.Fields($e,@('graph','ItemID','ItemNum','TotalMap','TotalMapID','tagID','areaString','Negate'))
        $name=ScenarioName ($config.Entries[[long]$v['/graph/m_PathID']])
        [pscustomobject]@{Type=$t;Graph=$name;Node=$e.id.ToString();Item=$v['/ItemID'];Num=$v['/ItemNum'];ClickTag=$v['/tagID'];Map=$v['/TotalMapID'];WholeMap=$v['/TotalMap'];Area=$v['/areaString'];Negate=$v['/Negate']}
    }
}
$relevant=@($all|Where-Object {$_.Item -in '22501','27103','27102' -or ($_.Type -eq 65 -and ($_.ClickTag -in '2','3','4','5','6' -or $_.Graph -like 'M1400*')) -or ($_.Type -eq 33 -and $_.Map -eq '1400')}|Sort-Object Type,Graph,Node)
$counts=foreach($t in 16,26,33,35,38,65){
    $group=@($all|Where-Object Type -eq $t)
    "type=$t inspected=$($group.Count) relevant=$(@($relevant|Where-Object Type -eq $t).Count)"
}
$relevant|Export-Csv "$PSScriptRoot/forest-scenarios.csv" -NoTypeInformation -Encoding utf8
$counts|Set-Content "$PSScriptRoot/scenario-scan-counts.txt" -Encoding utf8
$reagent=$config.Entries[[long]5674329535675862294]
$parent=$config.Fields($reagent,@('graph'))
$graph=$config.Entries[[long]$parent['/graph/m_PathID']]
if((ScenarioName $graph) -cne 'R10056-5'){throw 'Unexpected centipede-use graph'}
$graphData=$config.Fields($graph,@('nodes'))
$branches=foreach($kv in $graphData.GetEnumerator()){
    if($kv.Key -notmatch '/nodes/.+?/m_PathID$'){continue}
    $node=$config.Entries[[long]$kv.Value]
    $f=$config.Fields($node,@('partnerID','NpcID','ItemID','ItemNum','ScenarioKey','Key','Key1','Negate','taskLineType','TotalMapID','tagID','playType','functionType','text','textConfigKey'))
    [pscustomobject]@{Type=$node.type;Node=$node.id;Fields=(($f.GetEnumerator()|ForEach-Object {"$($_.Key)=$($_.Value)"}) -join ';')}
}
$branches|Sort-Object Type,Node|Export-Csv "$PSScriptRoot/R10056-5.csv" -NoTypeInformation -Encoding utf8
$counts
