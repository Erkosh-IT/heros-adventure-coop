param([Parameter(Mandatory)][string]$RunDirectory,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateSHA256)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$run=(Resolve-Path -LiteralPath $RunDirectory).Path
if((Split-Path $run) -ne (Resolve-Path "$mod/build").Path -or (Split-Path $run -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$'){throw 'Expected disposable dual run'}
$config=([xml](Get-Content "$run/Dual.wsb" -Raw)).Configuration
$mapped=@($config.MappedFolders.MappedFolder|Where-Object SandboxFolder -ceq 'C:\HeroSmoke')
if($config.Networking -cne 'Disable' -or $config.ClipboardRedirection -cne 'Disable' -or $config.ProtectedClient -cne 'Enable' -or
    $mapped.Count -ne 1 -or $mapped[0].ReadOnly -cne 'true' -or [IO.Path]::GetFullPath($mapped[0].HostFolder) -ne (Resolve-Path "$run/control").Path){throw 'Unexpected Sandbox configuration'}
$source="$mod/build/thelastgame-dual-867a31b396/control/pickup-regressions"
if((Get-FileHash "$source/manifest.json").Hash -cne '5DAA57CE543CD4812CB24390C9131083ED6DB48A307E6F9659FCDDBD18001348' -or
    (Get-FileHash "$source/pins.json").Hash -cne '9BC298643263F1C7E85A2D887CE9A3D3BC66EC3DD73B66D114CE3DCF19CBE356'){throw 'Archived fixture changed'}
$candidate="$mod/collectibles/bin/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $candidate).Hash -cne $CandidateSHA256 -or [Reflection.AssemblyName]::GetAssemblyName($candidate).Version -ne [version]'0.9.1.0'){throw 'Wrong 0.9.1 candidate'}
$dest=(New-Item -ItemType Directory "$run/control/collectible-regressions").FullName
$manifest=foreach($row in (Get-Content "$source/manifest.json" -Raw|ConvertFrom-Json)){
    $from=Join-Path $source $row.File
    if((Get-FileHash $from).Hash -cne $row.SHA256){throw "Changed fixture $($row.File)"}
    if($row.File -ceq 'release/HerosAdventureCoop.Diagnostics.dll'){$from=$candidate}
    if($row.File -ceq 'Run-Regressions.ps1'){$from="$PSScriptRoot/Run-Regressions.ps1"}
    $target=Join-Path $dest $row.File
    [void][IO.Directory]::CreateDirectory((Split-Path $target))
    Copy-Item -LiteralPath $from -Destination $target
    $hash=(Get-FileHash $target).Hash
    if($hash -cne (Get-FileHash $from).Hash){throw "Unverified copy $($row.File)"}
    [pscustomobject]@{File=$row.File;SHA256=$hash}
}
$pins=Get-Content "$source/pins.json" -Raw|ConvertFrom-Json
$pins.ArchivedSHA256='2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'
$pins.CandidateSHA256=$CandidateSHA256
$pins|ConvertTo-Json|Set-Content "$dest/pins.json" -Encoding UTF8
$manifest|ConvertTo-Json|Set-Content "$dest/manifest.json" -Encoding UTF8
$dest
