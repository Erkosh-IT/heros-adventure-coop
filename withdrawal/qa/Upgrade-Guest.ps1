param([ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped offline guest required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Guest has a network route'}
$old='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
$from=Get-Content 'C:\HeroResults/deposit-native-readback.json' -Raw|ConvertFrom-Json
$tag95=$from.HostRestart
$id=([guid]$from.Campaign).ToString('N')
$dll='HerosAdventureCoop.Diagnostics.dll'
$new="$PSScriptRoot/upgrade/$dll"
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or $from.Candidate -cne $old -or
    $tag95 -cnotmatch '^\d{3}$' -or $id -cne ([guid](Get-Content "$PSScriptRoot/campaign.txt" -Raw)).ToString('N') -or
    (Get-FileHash $new).Hash -cne $lab.Candidate -or [Reflection.AssemblyName]::GetAssemblyName($new).Version -ne [version]'0.9.6.0'){throw 'Unexpected migration identity'}
$fund='C:\HeroDual\withdrawal-funded'
if(Test-Path $fund){throw 'Funded checkpoint already exists'}
[void][IO.Directory]::CreateDirectory($fund)
. "$PSScriptRoot/SlotFiles.ps1"
$ledger="C:\HeroDual\Host\BepInEx\coop-stash-deposit-v1\$id\ledger.bin"
$ledgerHash=(Get-FileHash "C:\HeroResults/qa-$tag95-Host/deposit-ledger.bin").Hash
if((Get-FileHash $ledger).Hash -cne $ledgerHash){throw 'Unexpected funded ledger'}
Copy-Item -LiteralPath $ledger -Destination "$fund/ledger.bin"
foreach($role in 'Host','Join'){
    $be="C:\HeroDual\$role\BepInEx"
    if((Get-FileHash "$be/plugins/$dll").Hash -cne $old){throw "Unrecognized installed $role DLL"}
    $slot="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
    $expected=Get-Content "C:\HeroResults/qa-$tag95-$role/slot.json" -Raw|ConvertFrom-Json
    $files=@(GetSlotMembers $slot)
    if($files.Count -ne 16 -or $expected.Count -ne 16){throw 'Incomplete native slot'}
    [void][IO.Directory]::CreateDirectory("$fund/$role")
    foreach($file in $files){
        $row=@($expected|Where-Object File -ceq $file.Name)
        if($row.Count -ne 1 -or $row[0].SHA256 -cne (Get-FileHash $file.FullName).Hash){throw "Funded $role save differs"}
        Copy-Item -LiteralPath $file.FullName -Destination "$fund/$role/$($file.Name)"
        if((Get-FileHash "$fund/$role/$($file.Name)").Hash -cne $row[0].SHA256){throw 'Checkpoint copy differs'}
    }
}
foreach($role in 'Host','Join'){
    $be="C:\HeroDual\$role\BepInEx"
    $dst="$be/plugins/$dll"
    Copy-Item -LiteralPath $new -Destination "$dst.pending"
    [IO.File]::Replace("$dst.pending",$dst,"$dst.095-backup")
    if((Get-FileHash $dst).Hash -cne $lab.Candidate){throw 'Installed upgrade differs'}
    $cfg="$be/config/local.herosadventure.coop.diagnostics.cfg"
    Copy-Item -LiteralPath $cfg -Destination "$cfg.095-backup"
    Add-Content -LiteralPath $cfg -Value @('','[JoinWithdrawal]','Enabled = true') -Encoding ASCII
    & "$PSScriptRoot/Invoke-TransferGuest.ps1" -Mode install -Role $role
    $observer='HerosAdventureCoop.QA.WithdrawalCases.dll'
    $observerPin='CCAC119EB20C7091E4E22D0FF9EF68666C31DCAED2F7B494C814837AF62921C1'
    if((Get-FileHash "$PSScriptRoot/$observer").Hash -cne $observerPin -or (Test-Path "$be/plugins/$observer")){throw 'Unexpected QA observer'}
    Copy-Item -LiteralPath "$PSScriptRoot/$observer" -Destination "$be/plugins/$observer"
}
$meta=@{SourceTag=$tag95;Campaign=$id;Candidate095=$old;Candidate096=$lab.Candidate;Ledger=$ledgerHash;Tag=$Tag}
$meta|ConvertTo-Json|Set-Content "$fund/funded.json"
$meta|ConvertTo-Json|Set-Content "C:\HeroResults/funded-migration.json"
