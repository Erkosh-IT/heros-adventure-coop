param([Parameter(Mandatory)][string]$Candidate,[Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$ExpectedSHA256)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$file=(Resolve-Path -LiteralPath $Candidate).Path
if((Get-FileHash -LiteralPath $file).Hash -cne $ExpectedSHA256 -or [Reflection.AssemblyName]::GetAssemblyName($file).Version -ne [version]'0.9.5.0'){
    throw 'Candidate identity mismatch'
}
$old='BD9C91ED909C06F1E05DFC1DB03D9135EFB18631FAAF35690A4A666497A27CAB'
$base="$mod/build/team-stash-0.9.4-bd9c91ed/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $base).Hash -cne $old){throw '0.9.4 template mismatch'}
$run=(Resolve-Path (& "$mod/team-stash/qa/Prepare-StashLab.ps1" -Candidate $base)).Path
$c="$run/control"
$oldScope='TheLastGame GSE 0.9.4 disposable team stash'
$scope='TheLastGame GSE 0.9.5 disposable host deposit'
function ReplaceInCopy($path,$from,$to){
    $s=[IO.File]::ReadAllText($path)
    if(!$s.Contains($from)){throw "Unknown template in $path"}
    [IO.File]::WriteAllText($path,$s.Replace($from,$to),[Text.UTF8Encoding]::new($true))
}
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne $oldScope -or $lab.Candidate -cne $old -or (Get-FileHash "$run/Dual.wsb").Hash -cne $lab.WSBSHA256 -or (Get-FileHash "$c/Guest.ps1").Hash -cne $lab.GuestSHA256){throw 'Unexpected staged template'}
Copy-Item -LiteralPath $file -Destination "$run/release/HerosAdventureCoop.Diagnostics.dll" -Force
ReplaceInCopy "$c/character-release.json" $old $ExpectedSHA256
ReplaceInCopy "$c/ForestExit-Guest.ps1" $old $ExpectedSHA256
ReplaceInCopy "$c/Guest.ps1" '0.9.4.0' '0.9.5.0'
ReplaceInCopy "$c/Guest.ps1" '0.9.4 team stash' '0.9.5 deposit'
ReplaceInCopy "$c/Guest.ps1" '"CreateIfMissing = $createStash")' '"CreateIfMissing = $createStash",''[HostDeposit]'',"Enabled = $($role -ceq ''Host'')")'
foreach($name in 'Loot-Guest','Recovery-Guest'){ReplaceInCopy "$c/$name.ps1" $oldScope $scope}
ReplaceInCopy "$c/Recovery-Guest.ps1" 'coop-stash/' 'coop-stash-deposit-v1/'
ReplaceInCopy "$c/Recovery-Guest.ps1" '    Get-Content -LiteralPath "$be/LogOutput.log"' '    if($Role -ceq ''Host'' -and (Test-Path -LiteralPath $ledger -PathType Leaf)){Copy-Item -LiteralPath $ledger -Destination "$dest/deposit-ledger.bin" -ErrorAction Stop}
    Get-Content -LiteralPath "$be/LogOutput.log"'
ReplaceInCopy "$c/Recovery-Guest.ps1" 'if($operation -ceq ''replay''){' 'if($operation -ceq ''shortcut''){& "$PSScriptRoot/Press-DepositShortcut.ps1";return};if($operation -ceq ''deposit''){& "$PSScriptRoot/Press-Deposit.ps1";return};if($operation -ceq ''replay''){'
ReplaceInCopy "$c/Recovery-Guest.ps1" 'if($Mode -ceq ''deploy''){' 'if($Mode -ceq ''deploy''){& "$PSScriptRoot/Invoke-DepositInputGuest.ps1" -Mode install'
$inputDll="$PSScriptRoot/input/bin/HerosAdventureCoop.QA.DepositInput.dll"
if((Get-FileHash $inputDll).Hash -cne 'DE2FADB8684EAF48920B72B3CD5FE1776B30214D61D4B6AB7EA179A4B09A0A52'){throw 'Unknown QA-only dispatcher'}
Copy-Item $inputDll,"$PSScriptRoot/input/Invoke-DepositInputGuest.ps1" $c
Copy-Item "$PSScriptRoot/Press-Deposit.ps1" "$c/Press-DepositShortcut.ps1"
Copy-Item "$PSScriptRoot/Retain-PreimageGuest.ps1" $c
ReplaceInCopy "$c/Recovery-Guest.ps1" 'if($operation -ceq ''shortcut''){' 'if($operation -ceq ''retain''){& "$PSScriptRoot/Retain-PreimageGuest.ps1" -Mode retain -Tag $Tag;return};if($operation -ceq ''shortcut''){'
[IO.File]::WriteAllText("$c/Press-Deposit.ps1",'& "$PSScriptRoot/Invoke-DepositInputGuest.ps1" -Mode request',[Text.UTF8Encoding]::new($true))
foreach($f in Get-ChildItem "$run/verifiers" -File -Filter '*.ps1'){
    $script=[IO.File]::ReadAllText($f.FullName).Replace($oldScope,$scope).Replace($old,$ExpectedSHA256).Replace("'0.9.4'","'0.9.5'")
    [IO.File]::WriteAllText($f.FullName,$script,[Text.UTF8Encoding]::new($true))
}
$lab.Candidate=$ExpectedSHA256;$lab.Scope=$scope;$lab.GuestSHA256=(Get-FileHash "$c/Guest.ps1").Hash
$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json" -Encoding UTF8
if((Get-FileHash "$run/release/HerosAdventureCoop.Diagnostics.dll").Hash -cne $ExpectedSHA256){throw 'Copy mismatch'}
$boot=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
@{BootRecord=$boot.RecordId;BootUTC=$boot.TimeCreated.ToUniversalTime().ToString('o');Candidate=$ExpectedSHA256}|ConvertTo-Json|Set-Content "$run/physical-boot.json"
$run
