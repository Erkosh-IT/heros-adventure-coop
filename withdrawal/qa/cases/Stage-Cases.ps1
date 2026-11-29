param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../../..").Path
$r=(Resolve-Path -LiteralPath $Run).Path
if((Split-Path $r) -cne "$mod\build" -or !(Test-Path "$r/physical-boot.json") -or (Test-Path "$r/results/done.txt")){throw 'Active disposable dual lab required'}
$wsb=[xml][IO.File]::ReadAllText("$r/Dual.wsb")
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Offline Sandbox required'}
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
$live=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
if($live.RecordId -ne $boot.BootRecord -or $live.TimeCreated.ToUniversalTime().ToString('o') -cne $boot.BootUTC){throw 'Physical machine rebooted'}
$helper='HerosAdventureCoop.QA.WithdrawalCases.dll'
$hash='FF2EF5012337925194223F61E7C4C32F1FB483840F8CD1FDCF30F07027F0D4C0'
if((Get-FileHash "$PSScriptRoot/bin/$helper").Hash -cne $hash){throw 'Build the pinned case observer first'}
$control="$r/control"
foreach($src in "$PSScriptRoot/Case-Guest.ps1","$PSScriptRoot/Mixed-Guest.ps1","$PSScriptRoot/Withdrawal-TrafficGuest.ps1","$PSScriptRoot/bin/$helper"){
    $dest=Join-Path $control (Split-Path $src -Leaf)
    if(Test-Path $dest){
        if((Get-FileHash $dest).Hash -cne (Get-FileHash $src).Hash){throw "Occupied case control path $dest"}
    }else{Copy-Item -LiteralPath $src -Destination $dest}
}
$pinFile="$control/withdrawal-cases.sha256"
if(Test-Path $pinFile){if((Get-Content $pinFile -Raw).Trim() -cne $hash){throw 'Case helper pin differs'}}
else{$hash|Set-Content $pinFile -Encoding ascii}
$title='HerosAdventureCoop.QA.TitleDialogs.dll'
$titlePin='ED1126D5FE7E003092CA58D2C96C942CD58920530F3E80A9D00F1EA57EA71D45'
if((Get-FileHash "$PSScriptRoot/../title/bin/$title").Hash -cne $titlePin){throw 'Build the title helper first'}
foreach($src in "$PSScriptRoot/../title/bin/$title","$PSScriptRoot/../title/Install-TitleGuest.ps1"){
    $dest=Join-Path $control (Split-Path $src -Leaf)
    if(Test-Path $dest){if((Get-FileHash $dest).Hash -cne (Get-FileHash $src).Hash){throw 'Occupied title helper input'}}
    else{Copy-Item -LiteralPath $src -Destination $dest}
}
[pscustomobject]@{Run=$r;QAHelper=$hash;Staged=$true}
