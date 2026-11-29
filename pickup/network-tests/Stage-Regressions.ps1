param([Parameter(Mandatory)][string]$RunDirectory,[switch]$ReuseVerifiedFixtures)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$run=(Resolve-Path -LiteralPath $RunDirectory).Path
if((Split-Path $run) -ne (Resolve-Path "$mod/build").Path -or (Split-Path $run -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$'){throw 'Expected a disposable pickup run'}
$cfg=([xml](Get-Content "$run/Dual.wsb" -Raw)).Configuration
$mapping=@($cfg.MappedFolders.MappedFolder|Where-Object SandboxFolder -eq 'C:\HeroSmoke')
if($cfg.Networking -ne 'Disable' -or $cfg.ClipboardRedirection -ne 'Disable' -or $mapping.Count -ne 1 -or $mapping[0].ReadOnly -ne 'true' -or
  [IO.Path]::GetFullPath($mapping[0].HostFolder) -ne (Resolve-Path "$run/control").Path){throw 'Unexpected control mapping'}
$receipt=Get-Content "$run/pickup-dual-preflight.json" -Raw|ConvertFrom-Json
$base='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$candidate="$run/release/HerosAdventureCoop.Diagnostics.dll"
if($receipt.PluginSHA256 -notmatch '^[0-9A-F]{64}$' -or $receipt.Reference08SHA256 -cne $base -or
   (Get-FileHash $candidate).Hash -cne $receipt.PluginSHA256){throw 'Unverified candidate'}
$dest=(New-Item -ItemType Directory "$run/control/pickup-regressions").FullName
$manifest=[Collections.Generic.List[object]]::new()
function Stage($path,$relative){
    $to=Join-Path $dest $relative;[void][IO.Directory]::CreateDirectory((Split-Path $to))
    Copy-Item -LiteralPath $path -Destination $to
    $hash=(Get-FileHash $to).Hash
    if($hash -ne (Get-FileHash $path).Hash){throw "Staging mismatch for $relative"}
    $manifest.Add([pscustomobject]@{File=$relative;SHA256=$hash})
}
if($ReuseVerifiedFixtures){
    $from="$mod/build/thelastgame-dual-867a31b396/control/pickup-regressions"
    if((Get-FileHash "$from/manifest.json").Hash -cne '5DAA57CE543CD4812CB24390C9131083ED6DB48A307E6F9659FCDDBD18001348' -or
       (Get-FileHash "$from/pins.json").Hash -cne '9BC298643263F1C7E85A2D887CE9A3D3BC66EC3DD73B66D114CE3DCF19CBE356'){throw 'Verified fixture manifest changed'}
    foreach($entry in (Get-Content "$from/manifest.json" -Raw|ConvertFrom-Json)){
        if($entry.File -ceq 'release/HerosAdventureCoop.Diagnostics.dll'){Stage $candidate $entry.File;continue}
        $source=Join-Path $from $entry.File
        if((Get-FileHash $source).Hash -cne $entry.SHA256){throw "Changed regression fixture: $($entry.File)"}
        Stage $source $entry.File
    }
    $pins=Get-Content "$from/pins.json" -Raw|ConvertFrom-Json
    $pins.CandidateSHA256=$receipt.PluginSHA256
    $pins|ConvertTo-Json|Set-Content "$dest/pins.json" -Encoding UTF8
    $manifest|ConvertTo-Json|Set-Content "$dest/manifest.json" -Encoding UTF8
    $dest
    return
}
$work=(New-Item -ItemType Directory "$run/compiled-network-regressions").FullName
function Build($src,$app){
    & dotnet build "$src/$app.csproj" --configfile "$mod/mock/NuGet.Config" --nologo -v quiet | Out-Host
    if($LASTEXITCODE){throw "$app failed to compile"}
    foreach($ext in 'dll','deps.json','runtimeconfig.json'){Stage "$src/bin/Debug/net10.0/$app.$ext" "$app/$app.$ext"}
}
function Replace([string]$from,[string]$to,[string]$find,[string]$replacement){
    $text=[IO.File]::ReadAllText($from)
    if(!$text.Contains($find)){throw "Unrecognized test source $from"}
    [IO.File]::WriteAllText($to,$text.Replace($find,$replacement))
}
$env:DOTNET_CLI_HOME="$work/cli";$env:DOTNET_NOLOGO='1';$env:DOTNET_CLI_TELEMETRY_OPTOUT='1';$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$ref="$mod/build/character-transport-656a72f2c7"
foreach($n in 'NetworkTests','SimulatorTests','Simulator','net'){[void][IO.Directory]::CreateDirectory("$work/$n")}
Copy-Item -LiteralPath "$ref/SimulatorTests.csproj" -Destination "$work/NetworkTests/NetworkTests.csproj"
Copy-Item -LiteralPath "$mod/network-tests/Program.cs","$mod/network-tests/LoopbackRelay.cs" -Destination "$work/NetworkTests"
Copy-Item -LiteralPath "$PSScriptRoot/CompiledLink.cs.in" -Destination "$work/NetworkTests/CompiledLink.cs"
Build "$work/NetworkTests" 'NetworkTests'
foreach($n in 'DiamondLink','UdpWire'){Copy-Item "$mod/net/$n.cs" "$work/net"}
Copy-Item "$mod/simulator/Simulator.csproj" "$work/Simulator"
foreach($f in 'Program.cs','CaptureRelay.cs'){Replace "$mod/simulator/$f" "$work/Simulator/$f" '32181' '37981'}
Build "$work/Simulator" 'Simulator'
Copy-Item -LiteralPath "$ref/SimulatorTests.csproj","$ref/SimulatorProcess.cs" -Destination "$work/SimulatorTests"
Replace "$ref/ReportTap.cs" "$work/SimulatorTests/ReportTap.cs" '32181' '37981'
$text=[IO.File]::ReadAllText("$ref/PinnedHost.cs")
$old='internal const string ExpectedSha256 = "'+$base+'";'
if(!$text.Contains($old)){throw 'Unrecognized pinned loader'}
$text=$text.Replace($old,'internal static string ExpectedSha256 => Environment.GetEnvironmentVariable("HERO_QA_RELEASE_SHA256") ?? throw new InvalidOperationException("Missing test pin");')
[IO.File]::WriteAllText("$work/SimulatorTests/PinnedHost.cs",$text)
$text=[IO.File]::ReadAllText("$ref/Program.cs").Replace('32181','37981').Replace('pinned 0.8.0 DLL','pinned release DLL')
[IO.File]::WriteAllText("$work/SimulatorTests/Program.cs",$text)
Build "$work/SimulatorTests" 'SimulatorTests'
foreach($ext in 'dll','deps.json','runtimeconfig.json'){Stage "$mod/mock/bin/Debug/net10.0/Mock.$ext" "Mock/Mock.$ext"}
Stage $candidate 'release/HerosAdventureCoop.Diagnostics.dll'
Stage "$PSScriptRoot/Run-Regressions.ps1" 'Run-Regressions.ps1'
$manifest|ConvertTo-Json|Set-Content "$dest/manifest.json" -Encoding UTF8
[ordered]@{CandidateSHA256=$receipt.PluginSHA256;ArchivedSHA256=$base;SimulatorLoopbackPort=37981;
    NetworkTestsSourceSHA256=(Get-FileHash "$work/NetworkTests/Program.cs").Hash;OriginalNetworkTestsSourceSHA256=(Get-FileHash "$mod/network-tests/Program.cs").Hash;
    FixtureSHA256=(Get-FileHash "$dest/NetworkTests/NetworkTests.dll").Hash}|ConvertTo-Json|Set-Content "$dest/pins.json" -Encoding UTF8
$dest
