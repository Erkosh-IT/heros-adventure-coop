param([string]$CandidatePath,[string]$ExpectedHash)
$ErrorActionPreference='Stop'
$battle=(Resolve-Path "$PSScriptRoot/../..").Path
$project=(Resolve-Path "$battle/../..").Path
if(!$CandidatePath){$CandidatePath="$battle/bin/HerosAdventureCoop.Diagnostics.dll"}
if(!$ExpectedHash){$ExpectedHash=(Get-Content (Join-Path (Split-Path $CandidatePath) 'build.json') -Raw|ConvertFrom-Json).SHA256}
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_HOME="$project/offline-inspector/.dotnet-home"
& dotnet build "$PSScriptRoot/CodecTests.csproj" --configfile "$project/offline-inspector/NuGet.Config" --nologo -v:q
if($LASTEXITCODE){throw 'Failed to build starter wire test'}
& dotnet "$PSScriptRoot/bin/Debug/net10.0/CodecTests.dll" $CandidatePath $project $ExpectedHash
if($LASTEXITCODE){throw 'Starter wire test failed'}
