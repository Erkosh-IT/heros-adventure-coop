param([Parameter(Mandatory)][string]$Readback)
$ErrorActionPreference='Stop'
$mod=Split-Path (Split-Path $PSScriptRoot)
$snapshot=Get-Content -LiteralPath $Readback -Raw|ConvertFrom-Json
if(!$snapshot.Battle.Residents){throw 'A Host residents readback is required'}
$live=$snapshot.Battle.Residents|ConvertFrom-Json
$routes=Import-Csv "$mod/interaction/research/map-routes.csv"
$mapNames=Get-Content "$mod/interaction/research/map-names.txt" -Encoding UTF8
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path "$mod/../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip").Path)
try {
    $reader=[IO.StreamReader]::new($zip.GetEntry('Assets\GameRes\json\1\CharacterPoolData.txt').Open())
    try {$table=($reader.ReadToEnd()|ConvertFrom-Json).CharacterPoolData} finally {$reader.Dispose()}
} finally {$zip.Dispose()}
$byId=@{};foreach($row in $table){$byId[[int]$row.uid]=$row}
$matches=foreach($npc in $live){
    $row=$byId[[int]$npc.Id]
    if(!$row -or $row.interactiveGraph -or $row.duelAwards.Count -gt 0){continue}
    $dest=@($routes|Where-Object Dest -eq ([string]$npc.Map))
    if(!$dest.Count){continue}
    $titles=@($mapNames|Where-Object {$_ -like "* | MapName_$($npc.Map) | *"})
    [pscustomobject]@{Id=$npc.Id;Map=$npc.Map;HP=$npc.HP;Skills=$npc.Skills;ai=$row.battleTactics;Level=$row.level;
        NPC=$row.uName;Area=($titles -join ';');Arrivals=(($dest.Target|Sort-Object -Unique) -join ';');
        Basic=($row.basicInteractiveStates -join '|');Traits=($row.traits -join '|');Rewards=$row.duelAwards.Count}
}
$matches | Sort-Object @{Expression={[int]$_.Skills}},@{Expression={$_.ai -ne 'Coward'}},@{Expression={[math]::Abs(450-[int]$_.HP)}} | ConvertTo-Json -Depth 3
