$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$env:DOTNET_CLI_HOME="$PSScriptRoot/.cli"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
$env:DOTNET_NOLOGO='1'
$base="$mod/build/pickup-0.9.0-2bf42e63"
$old=(Get-Content "$base/build.json" -Raw|ConvertFrom-Json)
if((Get-FileHash "$base/HerosAdventureCoop.Diagnostics.dll").Hash -cne
    '2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'){throw 'Unexpected baseline'}
foreach($file in 'pickup/PickupJournal.cs','pickup/net/PickupChannel.cs','interaction/net/DiamondLink.cs','net/UdpWire.cs'){
    $entry=@($old.Sources|Where-Object File -ceq $file)
    if($entry.Count -ne 1 -or (Get-FileHash "$mod/$file").Hash -cne $entry[0].SHA256){throw "Baseline mismatch: $file"}
}
$cases=@{Host='E6A78B0845E75213735CE9D6D8B49A10BB1CC01DF7744C72479F84B80AA2DE4B'
    Join='3CF36A7F8AA2D524FCBAB0D5E18933B6D16B5FE42E02103FB3281D56B1EB83E5'}
$campaign='e85d5cdcf139153f8c1569f08a0290053160a115e7cd55fe0727717b3a7fa77a'
$result=(New-Item -ItemType Directory "$PSScriptRoot/results-$([guid]::NewGuid().ToString('N').Substring(0,10))").FullName
$copies=[IO.Directory]::CreateDirectory("$result/archived/coop-pickup/$campaign").FullName
foreach($role in $cases.Keys){
    $src="$mod/build/thelastgame-dual-867a31b396/results/040-$role-pickup-receipt.json"
    if((Get-FileHash $src).Hash -cne $cases[$role]){throw "Wrong archived $role receipt"}
    Copy-Item -LiteralPath $src -Destination "$copies/$($role.ToLowerInvariant()).json"
}
$log="$result/checks.log"
foreach($project in 'Current','Legacy'){
    & dotnet build "$PSScriptRoot/$project/$project.csproj" --configfile "$mod/mock/NuGet.Config"|Out-File "$result/$project-build.log" -Encoding utf8
    if($LASTEXITCODE){throw "$project build failed"}
    & dotnet "$PSScriptRoot/$project/bin/Debug/net10.0/$project.dll" $result $campaign|Tee-Object -FilePath $log -Append
    if($LASTEXITCODE){throw "$project journal checks failed"}
}
foreach($role in $cases.Keys){
    $src="$mod/build/thelastgame-dual-867a31b396/results/040-$role-pickup-receipt.json"
    if((Get-FileHash $src).Hash -cne $cases[$role] -or
        (Get-FileHash "$copies/$($role.ToLowerInvariant()).json").Hash -cne $cases[$role]){throw 'Archived input changed'}
}
[pscustomobject]@{Status='PASS';Scope='Production journal source and controlled filesystem data only';Originals=$cases;
    LegacySourceSHA256=(Get-FileHash "$mod/pickup/PickupJournal.cs").Hash;CandidateSourceSHA256=(Get-FileHash "$mod/collectibles/PickupJournal.cs").Hash;
    OriginalReceiptsUnchanged=$true}|ConvertTo-Json|Set-Content "$result/verdict.json" -Encoding UTF8
$result
