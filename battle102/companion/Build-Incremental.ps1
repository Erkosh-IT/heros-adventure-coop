param(
    [string]$OutputDirectory="$PSScriptRoot/bin",
    [ValidatePattern('^[A-F0-9]{64}$')][string]$CoreHash,
    [ValidatePattern('^[A-F0-9]{64}$')][string]$CoreManifestHash,
    [string]$CoreDirectory
)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$project=Split-Path $mod
$out=[IO.Path]::GetFullPath($OutputDirectory)
if([bool]$CoreHash -ne [bool]$CoreManifestHash){throw 'Specify both core pins'}
if(!$CoreHash){
    $CoreHash='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
    $CoreManifestHash='9458A0D589C9305C631A473ACAD838992F3BDA4035102F5FA94BE188142BFBEE'
}
$sha=[Security.Cryptography.SHA256]::Create()
function Digest($file){
    if(![IO.File]::Exists($file)){return ''}
    $stream=[IO.File]::OpenRead($file)
    try{return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose()}
}
if(!$CoreDirectory){
    $CoreDirectory="$mod/battle100/bin"
    if((Digest "$CoreDirectory/build.json") -cne $CoreManifestHash){$CoreDirectory="$mod/build/battle-0.10.0-$($CoreHash.Substring(0,8).ToLowerInvariant())"}
}
$coreJson="$CoreDirectory/build.json"
if((Digest $coreJson) -cne $CoreManifestHash -or (Digest "$CoreDirectory/HerosAdventureCoop.Diagnostics.dll") -cne $CoreHash){throw 'Core identity mismatch'}
$manifest="$out/build.json"
$stamp="$out/incremental-manifest.sha256"
function CacheHit{
    $manifestHash=Digest $manifest
    if(!$manifestHash){return $false}
    try{$m=[IO.File]::ReadAllText($manifest)|ConvertFrom-Json}catch{return $false}
    if($m.SHA256 -cnotmatch '^[0-9A-F]{64}$' -or $m.Core -cne $CoreHash -or $m.CoreManifest -cne $CoreManifestHash){return $false}
    # Use this wrapper's successful-build receipt, or bootstrap an existing pair from a reproduced archive.
    $known=[IO.File]::Exists($stamp) -and [IO.File]::ReadAllText($stamp) -ceq $manifestHash
    if(!$known){
        $archive="$mod/build/battle-0.10.2-$($m.SHA256.Substring(0,8).ToLowerInvariant())"
        if((Digest "$archive/build.json") -cne $manifestHash -or (Digest "$archive/HerosAdventureCoop.BattlePilot.dll") -cne $m.SHA256){return $false}
    }
    if((Digest "$out/HerosAdventureCoop.BattlePilot.dll") -cne $m.SHA256 -or (Digest "$out/CoreIdentity.g.cs") -cne $m.GeneratedSource){return $false}
    $ui=@(Get-ChildItem "$mod/battle102/ui/*.cs" -File|Sort-Object Name|ForEach-Object {"battle102/ui/"+$_.Name})
    $builtUi=@($m.Sources|Where-Object {$_.File.StartsWith('battle102/ui/')}|ForEach-Object File)
    if(!$ui.Count -or ($ui -join '|') -cne ($builtUi -join '|')){return $false}
    foreach($s in $m.Sources){
        if((Digest "$mod/$($s.File)") -cne $s.SHA256 -or (Digest "$out/inputs/$($s.SHA256)/$($s.File)") -cne $s.SHA256){return $false}
    }
    foreach($pin in $m.Compiler){
        $name,$expected=$pin -split ' ',2
        if((Digest "$env:ProgramFiles/dotnet/sdk/10.0.404/Roslyn/bincore/$name") -cne $expected){return $false}
    }
    foreach($pin in $m.References){
        $name,$expected=$pin -split ' ',2
        $found=$false
        foreach($dir in "$project/test-install/dotnet","$project/test-install/BepInEx/core","$project/offline-inspector/interop"){
            if((Digest "$dir/$name") -ceq $expected){$found=$true;break}
        }
        if(!$found){return $false}
    }
    return $true
}
$key=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($out.ToUpperInvariant()))).Replace('-','')
$lock=[Threading.Mutex]::new($false,"Local\HerosBattlePilotBuild-$key")
$held=$false
try{
    try{$held=$lock.WaitOne(120000)}catch [Threading.AbandonedMutexException]{$held=$true}
    if(!$held){throw 'Timeout waiting for pilot build'}
    if(CacheHit){Write-Output "Cache hit: exact battle pilot, archived sources, compiler and references verified ($out)";return}
    & "$PSScriptRoot/Build.ps1" -OutputDirectory $out -CoreHash $CoreHash -CoreManifestHash $CoreManifestHash -CoreDirectory $CoreDirectory
    [IO.File]::WriteAllText($stamp,(Digest $manifest),[Text.UTF8Encoding]::new($false))
}finally{
    if($held){$lock.ReleaseMutex()}
    $lock.Dispose()
    $sha.Dispose()
}
