$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath = (Resolve-Path "$PSScriptRoot/../../../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip").Path
$zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entries = @($zip.Entries | Where-Object FullName -ceq 'Assets\GameRes\json\1\BattleFieldData.txt')
    if ($entries.Count -ne 1) { throw 'Missing unique authored catalog' }
    $reader = [IO.StreamReader]::new($entries[0].Open())
    try { $rows = ($reader.ReadToEnd() | ConvertFrom-Json).BattleFieldData } finally { $reader.Dispose() }
    $example = @($rows | Where-Object uName -ceq 'M10070-4-1帮韩红玉')
    if ($example.Count -ne 1) { throw 'Missing unique authored formation example' }
    $controllable = @($rows | Where-Object {
        $_.alliesControlable -eq 'TRUE' -and [int]$_.playerMembersMax -gt 0 -and $_.allies.Count -gt 0
    })
    [ordered]@{
        ArchiveSHA256 = (Get-FileHash $zipPath -Algorithm SHA256).Hash
        Entry = $entries[0].FullName
        Fields = $rows.Count
        ControllableAuthoredAlliesWithPlayerCapacity = $controllable.Count
        Example = $example[0] | Select-Object uName,map,playerMembersMax,playerForceMembers,allies,alliesControlable,enemies,loots,randomLoots
    } | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 "$PSScriptRoot/catalog.json"
} finally { $zip.Dispose() }
