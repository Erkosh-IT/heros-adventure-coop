param([ValidatePattern('^\d{3}$')][string]$Tag,[ValidateSet('legacy','restore-current','host-input')][string]$Action)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Offline standard-user game lab required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
$legacy='1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'
$name='HerosAdventureCoop.Diagnostics.dll'
$plugins='C:\HeroDual\Join\BepInEx\plugins'
$dst="$plugins/$name"
$hostExe=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ieq 'C:\HeroDual\Host\Wulin.exe')
if($lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or $hostExe.Count -ne 1 -or
    (Get-FileHash "C:\HeroDual\Host\BepInEx\plugins\$name").Hash -cne $lab.Candidate -or
    (Get-FileHash "$PSScriptRoot/upgrade/$name").Hash -cne $lab.Candidate -or
    (Get-FileHash "$dst.095-backup").Hash -cne $legacy){throw 'Mixed test candidate or verified baseline differs'}
$config=Get-Content 'C:\HeroDual\Host\BepInEx\config\local.herosadventure.coop.diagnostics.cfg'
$id=[guid]($config|Select-String '^CampaignId = (.*)$').Matches[0].Groups[1].Value
$ledger="C:\HeroDual\Host\BepInEx\coop-stash-deposit-v1\$($id.ToString('N'))\ledger.bin"
$fund=Get-Content 'C:\HeroDual\withdrawal-funded\funded.json' -Raw|ConvertFrom-Json
if($id.ToString('N') -ceq $fund.Campaign -or !(Test-Path -LiteralPath $ledger)){throw 'Mixed test requires separate forest campaign'}
if($Action -ceq 'host-input'){
    $j=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ieq 'C:\HeroDual\Join\Wulin.exe')
    $jpin=(Get-FileHash $dst).Hash
    if($j.Count -ne 1 -or $jpin -cnotin $legacy,$lab.Candidate){throw 'Missing paired fixture'}
    $before=(Get-FileHash $ledger).Hash
    & "$PSScriptRoot/Invoke-TransferGuest.ps1" -Mode request -Role Host
    Start-Sleep -Seconds 2
    $after=(Get-FileHash $ledger).Hash
    if($before -cne $after){throw 'Empty forest campaign ledger unexpectedly changed'}
    @{Action=$Action;Host=$hostExe[0].Id;HostPin=$lab.Candidate;Join=$j[0].Id;JoinPin=$jpin;Ledger=$before;Campaign=$id.ToString('N')}|
        ConvertTo-Json|Set-Content "C:\HeroResults/mixed-$Tag.json"
    return
}
$liveJoin=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq 'C:\HeroDual\Join\Wulin.exe')
if($liveJoin.Count){
    if($Action -cne 'restore-current' -or $liveJoin.Count -ne 1 -or (Get-FileHash $dst).Hash -cnotin $legacy,$lab.Candidate){throw 'Stop disposable Join before switching'}
    $proc=$liveJoin[0];$null=$proc.Handle
    if(!$proc.CloseMainWindow() -or !$proc.WaitForExit(20000) -or $proc.ExitCode -ne 0){throw 'Could not normally close mixed Join'}
}
$archive='C:\HeroDual\mixed-version-test'
$observer='HerosAdventureCoop.QA.Eligibility.dll'
if($Action -ceq 'legacy'){
    if((Test-Path $archive) -or (Get-FileHash $dst).Hash -cne $lab.Candidate){throw 'Unexpected current test configuration'}
    [void][IO.Directory]::CreateDirectory($archive)
    if(Test-Path "$plugins/$observer"){
        if((Get-FileHash "$plugins/$observer").Hash -cne (Get-FileHash "$PSScriptRoot/$observer").Hash){throw 'Unrecognized eligibility observer'}
        Move-Item -LiteralPath "$plugins/$observer" -Destination "$archive/$observer"
    }
    Copy-Item -LiteralPath "$dst.095-backup" -Destination "$dst.pending"
    [IO.File]::Replace("$dst.pending",$dst,"$archive/$name")
    $wanted=$legacy
}else{
    $resident=(Get-FileHash $dst).Hash
    if($resident -cne $lab.Candidate){
        if((Get-FileHash "$archive/$name").Hash -cne $lab.Candidate -or $resident -cne $legacy){throw 'Unexpected mixed-test rollback state'}
        Copy-Item -LiteralPath "$archive/$name" -Destination "$dst.pending"
        [IO.File]::Replace("$dst.pending",$dst,"$archive/legacy-at-restore.dll")
    }
    if(Test-Path "$archive/$observer"){Move-Item -LiteralPath "$archive/$observer" -Destination "$plugins/$observer"}
    $wanted=$lab.Candidate
}
if((Get-FileHash $dst).Hash -cne $wanted){throw 'Join plugin copy differs'}
@{Action=$Action;JoinPin=$wanted;HostPin=$lab.Candidate;Host=$hostExe[0].Id;Ledger=(Get-FileHash $ledger).Hash;Campaign=$id.ToString('N')}|
    ConvertTo-Json|Set-Content "C:\HeroResults/mixed-$Tag.json"
