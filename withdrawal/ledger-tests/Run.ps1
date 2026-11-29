$ErrorActionPreference = 'Stop'
$evidence = Join-Path $PSScriptRoot ('evidence-' + [guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($evidence)
dotnet build "$PSScriptRoot/WithdrawalTests.csproj" -c Release --ignore-failed-sources
if ($LASTEXITCODE) { throw 'Withdrawal ledger fixture did not compile' }
dotnet "$PSScriptRoot/bin/Release/net10.0/WithdrawalTests.dll" "$evidence/store" "$PSScriptRoot/legacy/bin/Release/net10.0/Legacy.dll" |
    Tee-Object -FilePath "$evidence/checks.txt"
if ($LASTEXITCODE) { throw "Withdrawal ledger fixture failed. Evidence in $evidence" }
Write-Output $evidence
