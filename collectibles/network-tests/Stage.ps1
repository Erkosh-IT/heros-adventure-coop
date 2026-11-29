param([Parameter(Mandatory)][string]$RunDirectory)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$run=(Resolve-Path -LiteralPath $RunDirectory).Path
if((Split-Path $run) -ne (Resolve-Path "$mod/build").Path -or (Split-Path $run -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$'){throw 'Expected a staged offline QA run'}
$xml=[xml](Get-Content -LiteralPath "$run/Dual.wsb" -Raw)
$cfg=$xml.Configuration
$control=(Resolve-Path "$run/control").Path
$mapping=@($cfg.MappedFolders.MappedFolder|Where-Object SandboxFolder -eq 'C:\HeroSmoke')
if($cfg.Networking -ne 'Disable' -or $cfg.ClipboardRedirection -ne 'Disable' -or $cfg.ProtectedClient -ne 'Enable' -or
    $mapping.Count -ne 1 -or $mapping[0].ReadOnly -ne 'true' -or [IO.Path]::GetFullPath($mapping[0].HostFolder) -ne $control){throw 'Unexpected sandbox policy or read-only control mapping'}
$dest=(New-Item -ItemType Directory "$control/collectible-transport").FullName
$manifest=[Collections.Generic.List[object]]::new()
function Stage([string]$path,[string]$relative){
    $to=Join-Path $dest $relative
    [void][IO.Directory]::CreateDirectory((Split-Path $to))
    Copy-Item -LiteralPath $path -Destination $to
    $hash=(Get-FileHash -LiteralPath $to).Hash
    if((Get-FileHash -LiteralPath $path).Hash -cne $hash){throw "Staging mismatch: $relative"}
    $manifest.Add([pscustomobject]@{File=$relative;SHA256=$hash})
}
$runtime="$env:ProgramFiles\dotnet";$v='10.0.15'
Stage "$runtime/dotnet.exe" 'runtime/dotnet.exe'
foreach($part in "host/fxr/$v","shared/Microsoft.NETCore.App/$v"){
    foreach($f in Get-ChildItem "$runtime/$part" -File -Recurse){Stage $f.FullName ('runtime/'+$f.FullName.Substring($runtime.Length+1))}
}
$old="$mod/build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $old).Hash -cne '6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'){throw 'Archived plugin mismatch'}
Stage $old 'archive/HerosAdventureCoop.Diagnostics.dll'
$baseline="$mod/build/pickup-0.9.0-2bf42e63/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $baseline).Hash -cne '2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'){throw 'Wrong 0.9.0 baseline'}
Stage $baseline 'archive09/HerosAdventureCoop.Diagnostics.dll'
foreach($suffix in 'dll','runtimeconfig.json','deps.json'){Stage "$PSScriptRoot/bin/Debug/net10.0/CollectibleTests.$suffix" "app/CollectibleTests.$suffix"}
Stage "$PSScriptRoot/Run.ps1" 'Run.ps1'
$manifest | ConvertTo-Json | Set-Content "$dest/manifest.json" -Encoding UTF8
$dest
