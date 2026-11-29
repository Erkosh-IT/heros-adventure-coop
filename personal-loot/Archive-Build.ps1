param([Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Expected)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$src="$PSScriptRoot/bin/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $src).Hash -cne $Expected){throw 'Unexpected first build'}
& "$PSScriptRoot/Build.ps1" | Out-Null
if((Get-FileHash $src).Hash -cne $Expected){throw 'Rebuild differs from first build'}
$manifest=Get-Content "$PSScriptRoot/bin/build.json" -Raw|ConvertFrom-Json
if($manifest.SHA256 -cne $Expected){throw 'Unexpected manifest'}
$rel="$mod/build/personal-loot-0.9.3-$($Expected.Substring(0,8).ToLowerInvariant())"
if(Test-Path $rel){throw 'Archive already exists'}
[void][IO.Directory]::CreateDirectory($rel)
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::Open("$rel/source-0.9.3.zip",[IO.Compression.ZipArchiveMode]::Create)
try{
    foreach($member in $manifest.Sources){
        $file=(Resolve-Path (Join-Path $mod $member.File)).Path
        if(!$file.StartsWith($mod+'\',[StringComparison]::OrdinalIgnoreCase) -or (Get-FileHash $file).Hash -cne $member.SHA256){throw "Build input changed: $($member.File)"}
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file,$member.File.Replace('\','/'),[IO.Compression.CompressionLevel]::Optimal)
    }
}finally{$zip.Dispose()}
Copy-Item $src $rel
$manifest|Add-Member -NotePropertyName DeterministicRebuild -NotePropertyValue $true
$manifest|ConvertTo-Json -Depth 4|Set-Content "$rel/build.json" -Encoding UTF8
$rel
