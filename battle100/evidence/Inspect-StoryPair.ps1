param()
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=(Resolve-Path "$PSScriptRoot/../../../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip").Path
$zip=[IO.Compression.ZipFile]::OpenRead($archive)
$rows=@()
try{
 foreach($graph in 'B1000-2','R20063-1'){
    $entry=$zip.GetEntry("Assets\GameRes\Story\$graph.asset")
    if(!$entry){throw "Missing graph $graph"}
    $reader=[IO.StreamReader]::new($entry.Open())
    try{$content=$reader.ReadToEnd()}finally{$reader.Dispose()}
    $groups=@{}
    $target=@()
    foreach($node in ($content -split '(?m)^--- !u!')){
        if($node -notmatch '(?m)^  m_Name: (.+)$'){continue}
        $name=[regex]::Unescape($matches[1].Trim().Trim('"'))
        $groups[$name]=1+$groups[$name]
        if($node -match '(?m)^  partnerID: ([0-9]+)\s*$'){$target+=$matches[1]}
    }
    $rows+=@([ordered]@{Graph=$graph;NodeTypes=$groups;NativeTargetIds=@($target|Sort-Object -Unique);HasShopkeeperAsTarget=('20047' -in $target)})
 }
}finally{$zip.Dispose()}
$rows|ConvertTo-Json -Depth 6|Set-Content "$PSScriptRoot/observed-story-assets.json" -Encoding UTF8
