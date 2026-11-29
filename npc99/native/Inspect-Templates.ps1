$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zipPath=(Resolve-Path "$PSScriptRoot/../../../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip").Path
$archive=[IO.Compression.ZipFile]::OpenRead($zipPath)
try{
    $entry=$archive.GetEntry('Assets\GameRes\json\1\CharacterPoolData.txt')
    $reader=[IO.StreamReader]::new($entry.Open())
    try{$data=($reader.ReadToEnd()|ConvertFrom-Json).CharacterPoolData}finally{$reader.Dispose()}
    $scheduleReader=[IO.StreamReader]::new($archive.GetEntry('Assets\GameRes\json\1\SchedulData.txt').Open())
    try{$schedule=($scheduleReader.ReadToEnd()|ConvertFrom-Json).SchedulData}finally{$scheduleReader.Dispose()}
    $s=@{};foreach($entry in $schedule){$s[[string]$entry.uid]=$entry.timeString -join ';'}
    $rows=foreach($c in $data){
      if($c.uid -in 20042,20047 -or $c.homeLocation -match '(?:110[0-9]|1301|1400|114[0-9])' -or $c.uName -match '^无名(客栈|村|小村)'){
        [pscustomobject]@{Template=$c.uid;Name=$c.uName;Home=$c.homeLocation;Spawn=$c.genWithWorld;NpcType=$c.npcType;Graph=$c.interactiveGraph;Basic=$c.basicInteractiveStates -join '|';Talk=$c.InteractiveTalkingTempletes -join '|';Schedule=$s[[string]$c.schedul]}
      }
    }
    $rows | Export-Csv "$PSScriptRoot/fixture-templates.csv" -Encoding UTF8 -NoTypeInformation
    $rows|Select-Object -First 18|Format-Table -AutoSize
}finally{$archive.Dispose()}
