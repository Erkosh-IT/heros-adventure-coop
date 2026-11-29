param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
& "$mod/battle100/evidence/Check-Archives.ps1" -OutputFile "$OutputDirectory/prior-binaries.json"
$core='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
$coreDir="$mod/build/battle-0.10.0-247fe3ff"
if((Get-FileHash "$coreDir/HerosAdventureCoop.Diagnostics.dll").Hash -cne $core -or
   (Get-FileHash "$coreDir/build.json").Hash -cne '9458A0D589C9305C631A473ACAD838992F3BDA4035102F5FA94BE188142BFBEE'){throw 'Archived core differs'}
$pilots=[ordered]@{
    "$mod/battle100/companion/release/aa8dbb8f"='AA8DBB8F29403AEBE3E92244E61465295F4BC317A1432845533694D8DBAED75D'
    "$mod/build/battle-0.10.1-b6eba430"='B6EBA4305ED57D3B5273532B645EA8471E0DA93ADF6F8917F4011DB2CF5B8633'
    "$mod/build/battle-0.10.2-c14ed503"='C14ED5030C1D2016F8915BE297389C4E9E15D18A9857FE52EEC148217311969F'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$rows=foreach($dir in $pilots.Keys){
    $manifest=Get-Content "$dir/build.json" -Raw|ConvertFrom-Json
    $hash=(Get-FileHash "$dir/HerosAdventureCoop.BattlePilot.dll").Hash
    if($hash -cne $pilots[$dir] -or $hash -cne $manifest.SHA256 -or $manifest.Core -cne $core){throw "Archived pair differs in $dir"}
    $zip=[IO.Compression.ZipFile]::OpenRead("$dir/source.zip")
    $sha=[Security.Cryptography.SHA256]::Create()
    try{
        if($zip.Entries.Count -ne $manifest.Sources.Count){throw "Source count differs in $dir"}
        foreach($src in $manifest.Sources){
            $entry=$zip.GetEntry($src.File)
            if(!$entry){throw "Missing $($src.File)"}
            $stream=$entry.Open()
            try{$digest=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose()}
            if($digest -cne $src.SHA256){throw "Source differs in $dir $($src.File)"}
        }
    }finally{$zip.Dispose();$sha.Dispose()}
    [ordered]@{Pilot=$hash;Sources=$manifest.Sources.Count;Archive=(Get-FileHash "$dir/source.zip").Hash}
}
$rows|ConvertTo-Json|Set-Content "$OutputDirectory/combat-archives.json" -Encoding UTF8
