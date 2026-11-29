param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Release)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
$rel=(Resolve-Path $Release).Path
$dll='HerosAdventureCoop.Diagnostics.dll'
$pin=(Get-Content "$rel/build.json" -Raw|ConvertFrom-Json).SHA256
$old='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
$c="$r/control"
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
$from=Get-Content "$r/results/deposit-native-readback.json" -Raw|ConvertFrom-Json
if((Split-Path $r) -cne "$m\build" -or $lab.Candidate -cne $old -or $from.Candidate -cne $old -or
    $from.HostPills -ne 1 -or $from.JoinPills -ne 0 -or $from.StashPills -ne 1 -or
    (Get-FileHash "$rel/$dll").Hash -cne $pin -or (Test-Path "$r/results/done.txt")){throw 'Funded running 095 lab and archived 096 candidate required'}
$wsb=[xml][IO.File]::ReadAllText("$r/Dual.wsb")
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable' -or
    (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256){throw 'Isolation changed'}
$c95=[IO.Directory]::CreateDirectory("$r/control-before-upgrade").FullName
& "$PSScriptRoot/title/Stage-Controllers.ps1" -Control $c -Backup $c95
foreach($f in 'Recovery-Guest.ps1','Loot-Guest.ps1','ForestExit-Guest.ps1','recovery-lab.json','character-release.json'){
    Copy-Item -LiteralPath "$c/$f" -Destination $c95
}
$scope='TheLastGame GSE 0.9.6 disposable withdrawal'
function UpdateCopy($path,$fromText,$toText){
    $s=[IO.File]::ReadAllText($path)
    if(!$s.Contains($fromText)){throw "Unexpected template in $path"}
    [IO.File]::WriteAllText($path,$s.Replace($fromText,$toText),[Text.UTF8Encoding]::new($true))
}
[void][IO.Directory]::CreateDirectory("$c/upgrade")
Copy-Item "$rel/$dll" "$c/upgrade"
Copy-Item "$PSScriptRoot/Upgrade-Guest.ps1","$PSScriptRoot/input/Invoke-TransferGuest.ps1","$PSScriptRoot/input/bin/HerosAdventureCoop.QA.TransferInput.dll","$PSScriptRoot/Verify-GuestTransferMac.ps1" $c
foreach($name in 'Recovery-Guest','Loot-Guest'){UpdateCopy "$c/$name.ps1" $lab.Scope $scope}
UpdateCopy "$c/Recovery-Guest.ps1" "    if(`$operation -ceq 'retain')" @'
    if($operation -ceq 'upgrade96'){& "$PSScriptRoot/Upgrade-Guest.ps1" -Tag $Tag;return}
    if($operation -ceq 'withdraw'){& "$PSScriptRoot/Invoke-TransferGuest.ps1" -Mode request -Role Join;return}
    if($operation -ceq 'case96'){& "$PSScriptRoot/Case-Guest.ps1" -Tag $Tag;return}
    if($operation -ceq 'retain')
'@
UpdateCopy "$c/Recovery-Guest.ps1" '    Get-Content -LiteralPath "$be/LogOutput.log"' @'
    if($Role -ceq 'Join'){
        $journal="$be/coop-withdrawal-v1/$campaign/recipient.bin"
        if(Test-Path $journal -PathType Leaf){Copy-Item $journal "$dest/recipient.bin" -ErrorAction Stop}
    }
    & "$PSScriptRoot/Verify-GuestTransferMac.ps1" -Role $Role -Directory $dest -Campaign $campaign
    Get-Content -LiteralPath "$be/LogOutput.log"
'@
UpdateCopy "$c/ForestExit-Guest.ps1" $old $pin
UpdateCopy "$c/character-release.json" $old $pin
foreach($f in Get-ChildItem "$r/verifiers" -File -Filter '*.ps1'){
    Copy-Item $f.FullName "$c95/$($f.Name)"
    $s=[IO.File]::ReadAllText($f.FullName).Replace($lab.Scope,$scope).Replace($old,$pin).Replace("'0.9.5'","'0.9.6'")
    [IO.File]::WriteAllText($f.FullName,$s,[Text.UTF8Encoding]::new($true))
}
$lab.Scope=$scope
$lab.Candidate=$pin
$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json" -Encoding UTF8
$pin|Set-Content "$c/withdrawal-case-candidate.txt" -Encoding ASCII
