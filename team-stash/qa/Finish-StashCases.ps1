param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$d="$r/results"
$cases=Get-Content "$d/stash-cases.json" -Raw|ConvertFrom-Json
if(!$cases.Corrupt -or !(Test-Path "$d/$($cases.Corrupt).status")){throw 'Corruption case not yet complete'}
$null=& "$PSScriptRoot/Verify-StashCases.ps1" -Run $r -Through All
& "$r/verifiers/Test-PersonalAsymmetricReload.ps1" -Run $r
$proof=Get-ChildItem "$d/asymmetric-stove-*.json" -File|Select-Object -Last 1
if(!$proof){throw 'No asymmetric proof'}
$asym=Get-Content $proof.FullName -Raw|ConvertFrom-Json
$bad=Get-Content "$d/stash-corrupted-$($cases.Corrupt).json" -Raw|ConvertFrom-Json
foreach($tag in $asym.Start,$asym.HostOnly,$asym.Saved,$asym.FreshReload){
    $state=Get-Content "$d/qa-$tag-Host/stash-storage.json" -Raw|ConvertFrom-Json
    $ledger=@($state.Files|Where-Object File -ceq 'ledger.bin')
    if($ledger.Count -ne 1 -or $ledger[0].SHA256 -cne $bad.After){throw 'Damaged ledger was overwritten during independent personal progression'}
}
$null=& "$PSScriptRoot/../../recovery/qa/Send92.ps1" -Run $r -Lines 'Host end'
