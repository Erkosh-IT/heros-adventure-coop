param([ValidatePattern('^[0-9]{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Both offline guest roles must be stopped'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count})){throw 'Unexpected guest route'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
$spec=Get-Content "$PSScriptRoot/withdrawal-repin-spec.json" -Raw|ConvertFrom-Json
$receipt=Get-Content 'C:\HeroResults/funded-migration.json' -Raw|ConvertFrom-Json
$name='HerosAdventureCoop.Diagnostics.dll'
$fund='C:\HeroDual\withdrawal-funded'
$witness='C:\HeroResults/withdrawal-repin.json'
if($spec.From -cne $receipt.Candidate096){
    $prior=Get-Content $witness -Raw|ConvertFrom-Json
    if($prior.From -cne $receipt.Candidate096 -or $prior.To -cne $spec.From -or $prior.Ledger -cne $receipt.Ledger -or
        $prior.Campaign -cne $receipt.Campaign -or $prior.VerifiedRoleBinaries -ne 2 -or $prior.VerifiedNativeMembers -ne 32){throw 'Unproven prior candidate'}
    $witness='C:\HeroResults/withdrawal-repin-final.json'
}
if((Test-Path $witness) -or $lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or $spec.To -cne $lab.Candidate -or $spec.Campaign -cne $receipt.Campaign -or $spec.To -ceq $spec.From -or (Get-FileHash "$PSScriptRoot/upgrade/$name").Hash -cne $spec.To -or [Reflection.AssemblyName]::GetAssemblyName("$PSScriptRoot/upgrade/$name").Version -ne [version]'0.9.6.0'){throw 'Repin identity mismatch'}
if(Test-Path ('C:\HeroDual\Join\BepInEx\coop-withdrawal-v1\'+$spec.Campaign+'\recipient.bin')){throw 'Join journal exists; require untouched funding'}
$ledger="C:\HeroDual\Host\BepInEx\coop-stash-deposit-v1\$($spec.Campaign)\ledger.bin"
if((Get-FileHash $ledger).Hash -cne $receipt.Ledger -or (Get-FileHash "$fund/ledger.bin").Hash -cne $receipt.Ledger){throw 'Legacy funded ledger mismatch'}
. "$PSScriptRoot/SlotFiles.ps1"
$targets=foreach($role in 'Host','Join'){
    $target="C:\HeroDual\$role\BepInEx\plugins/$name"
    if((Get-FileHash $target).Hash -cne $spec.From -or (Test-Path "$target.$($spec.From).backup")){throw 'Unknown previous plugin'}
    $slot="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
    $members=@(GetSlotMembers $slot)
    if($members.Count -ne 16){throw 'Incomplete original funding save'}
    foreach($file in $members){if((Get-FileHash $file.FullName).Hash -cne (Get-FileHash "$fund/$role/$($file.Name)").Hash){throw "Changed native $role Save0"}}
    $target
}
foreach($target in $targets){
    $next="$target.$($spec.To).pending"
    if(Test-Path $next){throw 'Unexpected pending candidate'}
    Copy-Item -LiteralPath "$PSScriptRoot/upgrade/$name" -Destination $next
    if((Get-FileHash $next).Hash -cne $spec.To){throw 'Bad staged copy'}
    [IO.File]::Replace($next,$target,"$target.$($spec.From).backup")
}
foreach($target in $targets){if((Get-FileHash $target).Hash -cne $spec.To){throw 'Incomplete pair replacement'}}
@{From=$spec.From;To=$spec.To;Campaign=$spec.Campaign;Ledger=$receipt.Ledger;VerifiedRoleBinaries=2;VerifiedNativeMembers=32;Tag=$Tag}|ConvertTo-Json | Set-Content $witness
