param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$mod=(Resolve-Path "$PSScriptRoot/../../..").Path
if((Split-Path $r) -cne "$mod\build" -or (Test-Path "$r/results/done.txt")){throw 'Expected running lab in mod/build'}
$c="$r/control"
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
$proof=Get-Content "$r/results/deposit-native-readback.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or $proof.Candidate -cne $lab.Candidate -or
    $proof.StashPills -ne 1 -or $proof.HostPills -ne 1 -or $proof.JoinPills -ne 0 -or
    (Get-FileHash "$r/release/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Verified positive run required'}
$src="$c/Recovery-Guest.ps1"
$backup="$r/verifiers/Recovery-Guest-before-cut.ps1"
if(Test-Path $backup){throw 'Secondary extension already staged'}
$old=[IO.File]::ReadAllText($src)
$needle='if($operation -ceq ''deposit''){'
$slot='$store="$be/coop-stash-deposit-v1/$campaign"'
if(!$old.Contains($needle) -or !$old.Contains($slot)){throw 'Unrecognized initial stage script'}
$new=$old.Replace($needle,@'
if($operation -cin 'cut-new','forest-new','cut','remove'){& "$PSScriptRoot/Cut-DepositGuest.ps1" -Mode $operation -Tag $Tag;return}
    if($operation -ceq 'deposit'){
'@).Replace($slot,@'
if(Test-Path 'C:\HeroDual\deposit-test-campaign.txt'){$campaign=[guid]::ParseExact((Get-Content 'C:\HeroDual\deposit-test-campaign.txt' -Raw).Trim(),'D').ToString('N')}
$store="$be/coop-stash-deposit-v1/$campaign"
'@)
$name='HerosAdventureCoop.QA.DepositCut.dll'
$simpleRetry='if($operation -ceq ''deposit''){& "$PSScriptRoot/Press-Deposit.ps1";return}'
if(!$new.Contains($simpleRetry)){throw 'Unrecognized retry dispatch'}
$new=$new.Replace($simpleRetry,'if($operation -ceq ''deposit''){if(Get-ChildItem $out -Directory -Filter ''deposit-cut-*''|Where-Object {Test-Path "$($_.FullName)/stopped.json"}){& "$PSScriptRoot/Repeat-DepositGuest.ps1" -Tag $Tag}else{& "$PSScriptRoot/Press-Deposit.ps1"};return}')
if((Get-FileHash "$PSScriptRoot/bin/$name").Hash -cne 'B82531F00D6321045581FEAE32F198C136E39BB45C7777A3D7425E74208E53EA'){throw 'Unexpected cut helper'}
foreach($inputFile in "$PSScriptRoot/bin/$name","$PSScriptRoot/Cut-DepositGuest.ps1","$PSScriptRoot/Repeat-DepositGuest.ps1"){
    $dest=Join-Path $c (Split-Path $inputFile -Leaf)
    if(Test-Path $dest){throw "File already staged: $dest"}
    Copy-Item -LiteralPath $inputFile -Destination $dest
}
Copy-Item -LiteralPath $src -Destination $backup
[IO.File]::WriteAllText($src,$new,[Text.UTF8Encoding]::new($true))
