$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot ('evidence-'+[guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($dir)
dotnet build "$PSScriptRoot/RecipientTests.csproj" --ignore-failed-sources -c Release
if($LASTEXITCODE){throw 'Recipient journal fixture compilation failed'}
dotnet "$PSScriptRoot/bin/Release/net10.0/RecipientTests.dll" $dir | Tee-Object -FilePath "$dir/checks.txt"
if($LASTEXITCODE){throw 'Recipient journal fixture failed'}
$dir
