$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$env:DOTNET_CLI_HOME = Join-Path $root 'offline-inspector/.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $root 'offline-inspector/.nuget'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
dotnet build (Join-Path $PSScriptRoot 'NetworkTests.csproj') --configfile (Join-Path $PSScriptRoot '../mock/NuGet.Config')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet (Join-Path $PSScriptRoot 'bin/Debug/net10.0/NetworkTests.dll')
exit $LASTEXITCODE
