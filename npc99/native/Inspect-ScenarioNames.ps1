$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead((Resolve-Path "$PSScriptRoot/../../../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip"))
try{
 $rows=foreach($entry in $archive.Entries){
    if($entry.FullName -cnotmatch '^Assets\\GameRes\\Scenario\\(R2000[29]-[\w-]+)\.asset$'){continue}
    $graph=$Matches[1]
    $reader=[IO.StreamReader]::new($entry.Open());try{$raw=$reader.ReadToEnd()}finally{$reader.Dispose()}
    $names=@([regex]::Matches($raw,'(?m)^  m_Name: (.+)$')|ForEach-Object {[regex]::Unescape($_.Groups[1].Value.Trim('"').Trim())}|Where-Object {$_ -ne $graph -and $_ -ne ''}|Sort-Object -Unique)
    [pscustomobject]@{Graph=$graph;AuthoredNodeNames=$names -join '|'}
 }
 $rows|Export-Csv "$PSScriptRoot/template-scenarios.csv" -NoTypeInformation -Encoding UTF8
}finally{$archive.Dispose()}
