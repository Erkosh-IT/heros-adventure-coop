param([switch]$Reproduce)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$bin="$PSScriptRoot/bin"
$name='HerosAdventureCoop.Diagnostics.dll'
$b=Get-Content "$bin/build.json" -Raw|ConvertFrom-Json
if((Get-FileHash "$bin/$name").Hash -cne $b.SHA256){throw 'Build manifest differs from candidate'}
$dest="$mod/build/battle-0.10.0-"+$b.SHA256.Substring(0,8).ToLowerInvariant()
if($Reproduce){
    & "$PSScriptRoot/Build.ps1" -Force -OutputDirectory "$bin/reproduction"
    if((Get-FileHash "$bin/reproduction/$name").Hash -cne $b.SHA256){throw 'Independent compilation differs'}
}
if(!(Test-Path -LiteralPath $dest)){
    $stage=[IO.Directory]::CreateDirectory("$dest.staging-$([guid]::NewGuid().ToString('N'))").FullName
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::Open("$stage/source-0.10.0.zip",'Create')
    try{foreach($s in $b.Sources){
        $path="$mod/$($s.File)"
        if((Get-FileHash $path).Hash -cne $s.SHA256){throw "Rebuild required for $path"}
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,$s.File)
    }}finally{$zip.Dispose()}
    Copy-Item -LiteralPath "$bin/$name","$bin/build.json" -Destination $stage
    [IO.Directory]::Move($stage,$dest)
}
if((Get-FileHash "$dest/$name").Hash -cne $b.SHA256 -or !(Test-Path "$dest/source-0.10.0.zip")){throw 'Archived candidate mismatch'}
Write-Output $dest

