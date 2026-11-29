param()
$ErrorActionPreference='Stop'
$deposit=(Resolve-Path "$PSScriptRoot/..").Path
$mod=Split-Path $deposit
$env:DOTNET_CLI_HOME=(Resolve-Path "$mod/../offline-inspector/.dotnet-home").Path
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
foreach($suite in 'ledger-tests','link-tests'){
    $project=@(Get-ChildItem "$deposit/$suite" -File -Filter '*.csproj')
    if($project.Count -ne 1){throw "Unexpected project layout for $suite"}
    & dotnet build $project[0].FullName --configfile "$mod/mock/NuGet.Config" -v quiet
    if($LASTEXITCODE){throw "$suite build failed"}
    $out=[IO.Directory]::CreateDirectory("$deposit/$suite/evidence-$([guid]::NewGuid().ToString('N'))").FullName
    $dll="$deposit/$suite/bin/Debug/net10.0/$($project[0].BaseName).dll"
    & dotnet $dll "$out/state" | Tee-Object -FilePath "$out/checks.txt"
    if($LASTEXITCODE){throw "$suite failed. See $out/checks.txt"}
}
