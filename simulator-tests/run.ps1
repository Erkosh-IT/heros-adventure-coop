param([string]$SimulatorPath)
$ErrorActionPreference = 'Stop'
$mod = (Resolve-Path "$PSScriptRoot/..").Path
$root = Split-Path $mod
$env:DOTNET_CLI_HOME = "$root/offline-inspector/.dotnet-home"
$env:NUGET_PACKAGES = "$root/offline-inspector/.nuget"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$nuget = "$mod/mock/NuGet.Config"
if (!$SimulatorPath) {
    dotnet build "$mod/simulator/Simulator.csproj" --configfile $nuget
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $SimulatorPath = "$mod/simulator/bin/Debug/net10.0/Simulator.dll"
}
$sim = (Resolve-Path -LiteralPath $SimulatorPath).Path
$plugin = "$mod/build/network-0.7.0-offline-tested/HerosAdventureCoop.Diagnostics.dll"
dotnet build "$PSScriptRoot/SimulatorTests.csproj" --configfile $nuget
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet "$PSScriptRoot/bin/Debug/net10.0/SimulatorTests.dll" $plugin $sim
exit $LASTEXITCODE
