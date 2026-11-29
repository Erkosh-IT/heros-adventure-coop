param()
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$pin='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
$run=& "$mod/deposit/qa/Prepare-DepositLab.ps1" -Candidate "$mod/build/deposit-0.9.5-1819dbdf/HerosAdventureCoop.Diagnostics.dll" -ExpectedSHA256 $pin
& "$mod/replay97/qa/Prepare-FundingNavigator.ps1" -Run $run
& "$mod/replay97/qa/Use-FundingSeed.ps1" -Run $run
if(!(Test-Path "$run/funding-seed.json")){throw 'Missing 2/0 genuine native checkpoint'}
[xml]$wsb=Get-Content "$run/Dual.wsb" -Raw
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Unexpected guest configuration'}
$run
