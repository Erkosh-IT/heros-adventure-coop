$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$bin="$PSScriptRoot/bin"
$manifest=Get-Content -Raw -LiteralPath "$bin/build.json"|ConvertFrom-Json
$dll='HerosAdventureCoop.BattlePilot.dll'
$rebuild=(Get-FileHash -LiteralPath "$PSScriptRoot/reproduction/$dll").Hash
if((Get-FileHash -LiteralPath "$bin/$dll").Hash -cne $manifest.SHA256 -or $rebuild -cne $manifest.SHA256){throw 'Independent build mismatch'}
$archive=[IO.Directory]::CreateDirectory("$mod/build/battle-0.10.3-$($rebuild.Substring(0,8).ToLowerInvariant())").FullName
function Preserve($from,$to){
    if(Test-Path -LiteralPath $to){
        if ((Get-FileHash -LiteralPath $from).Hash -cne (Get-FileHash -LiteralPath $to).Hash){throw "Refusing to replace $to"}
    }else{[IO.File]::Copy($from,$to,$false)}
}
Preserve "$bin/$dll" "$archive/$dll"
Preserve "$bin/build.json" "$archive/build.json"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$pending="$bin/source.$([guid]::NewGuid().ToString('N')).zip"
try{
    $zip=[IO.Compression.ZipFile]::Open($pending,[IO.Compression.ZipArchiveMode]::Create)
    try{
        foreach($s in $manifest.Sources|Sort-Object File){
            $source="$bin/inputs/$($s.SHA256)/$($s.File)"
            if(!(Test-Path -LiteralPath $source)){ $source="$mod/$($s.File)" }
            if((Get-FileHash -LiteralPath $source).Hash -cne $s.SHA256){throw "Changed input $source"}
            $entry=$zip.CreateEntry($s.File,[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $dest=$entry.Open()
            try{$bytes=[IO.File]::ReadAllBytes($source);$dest.Write($bytes,0,$bytes.Length)}finally{$dest.Dispose()}
        }
    }finally{$zip.Dispose()}
    Preserve $pending "$archive/source.zip"
}finally{if(Test-Path -LiteralPath $pending){[IO.File]::Delete($pending)}}
Write-Output "PASS two reproducible builds, source manifest and archive $archive"
