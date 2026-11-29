param([Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$ExpectedSHA256,
      [string]$PluginFile)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$root=Split-Path $mod
if(!$PluginFile){$PluginFile=Join-Path $PSScriptRoot '../bin/HerosAdventureCoop.Diagnostics.dll'}
$plugin=(Resolve-Path -LiteralPath $PluginFile).Path
if((Get-FileHash -LiteralPath $plugin).Hash -ne $ExpectedSHA256 -or [Reflection.AssemblyName]::GetAssemblyName($plugin).Version -ne [version]'0.8.0.0'){throw 'Expected the explicitly pinned 0.8.0 plugin'}
$cap=(New-Item -ItemType Directory "$mod/build/character-transport-$([guid]::NewGuid().ToString('N').Substring(0,10))").FullName
$env:DOTNET_CLI_HOME="$root/offline-inspector/.dotnet-home"
$env:NUGET_PACKAGES="$root/offline-inspector/.nuget"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$sim="$mod/simulator/bin/Debug/net10.0/Simulator.dll"
$nuget="$mod/mock/NuGet.Config"
& dotnet build "$mod/simulator/Simulator.csproj" --configfile $nuget
if($LASTEXITCODE){throw 'Simulator compilation failed'}
# Reuse the existing test program verbatim except for its version label and pinned DLL.
Copy-Item -LiteralPath "$mod/simulator-tests/SimulatorTests.csproj","$mod/simulator-tests/ReportTap.cs","$mod/simulator-tests/SimulatorProcess.cs" -Destination $cap
$old='82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'
foreach($name in 'PinnedHost.cs','Program.cs'){
    $source=[IO.File]::ReadAllText("$mod/simulator-tests/$name")
    if($name -eq 'PinnedHost.cs' -and ([regex]::Matches($source,$old)).Count -ne 1){throw 'Unexpected fixture pin declaration'}
    [IO.File]::WriteAllText("$cap/$name",$source.Replace($old,$ExpectedSHA256.ToUpperInvariant()).Replace('0.7.0 DLL','0.8.0 DLL').Replace('0.7.0 plugin','0.8.0 plugin'))
}
& dotnet build "$cap/SimulatorTests.csproj" --configfile $nuget
if($LASTEXITCODE){throw 'Test compilation failed'}
$output=& dotnet "$cap/bin/Debug/net10.0/SimulatorTests.dll" $plugin $sim
$code=$LASTEXITCODE
@("Plugin SHA256=$ExpectedSHA256";"Simulator SHA256=$((Get-FileHash $sim).Hash)";$output;"exit=$code")|Set-Content "$cap/compiled-transport.log" -Encoding utf8
$output
if($code){throw "Compiled transport test failed: $cap/compiled-transport.log"}
"Evidence: $cap/compiled-transport.log"
