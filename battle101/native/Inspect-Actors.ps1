param([string]$Output)
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z=[IO.Compression.ZipFile]::OpenRead((Resolve-Path "$PSScriptRoot/../../../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip").Path)
function Rows($name){
    $stream=[IO.StreamReader]::new($z.GetEntry("Assets\GameRes\json\1\$name.txt").Open())
    try{($stream.ReadToEnd()|ConvertFrom-Json).$name}finally{$stream.Dispose()}
}
try{
 $all=Rows CharacterPoolData
 $candidates=@($all|Where-Object {
   $_.npcType -ceq 'Neutual' -and !$_.interactiveGraph -and $_.duelAwards.Count -eq 0 -and $_.kungfu.Count -eq 0 -and
   ($_.battleTactics -ceq 'Coward' -or $_.epR[0] -eq '0') -and ([int]$_.level -gt 35 -or [int]$_.hpR[0] -gt 150)
 }|Select-Object uid,uName,level,chaCon,hpR,epR,homeLocation,battleTactics,genWithWorld,traits)
 $candidates|ConvertTo-Json -Depth 4|Set-Content "$PSScriptRoot/candidates.json" -Encoding UTF8
 $candidates|Select-Object -First 40 uid,uName,level,chaCon,hpR,homeLocation,battleTactics|Format-Table -AutoSize
}finally{$z.Dispose()}