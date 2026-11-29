param([ValidateSet('Install','Travel')][string]$Action)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Disposable guest required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Non-local interface present'}
$root='C:\HeroDual\Host'
$production='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
$pin='FBF8CCED90F5C691A51A2E3C6B147C804130BCE93BB09A4037B723E7742A7BA3'
$name='HerosAdventureCoop.QA.ForestExit.dll'
$plugin="$root/BepInEx/plugins/$name"
if((Get-FileHash "$root/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $production -or
    (Get-FileHash "$PSScriptRoot/$name").Hash -cne $pin -or
    (Get-Content "$PSScriptRoot/personal-map-sha256.txt" -Raw).Trim() -cne $pin){throw 'Wrong staged builds'}
$procs=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$root\Wulin.exe")
if($Action -ceq 'Install'){
    if($procs.Count){throw 'Stop the Host before installing the QA helper'}
    if(!(Test-Path $plugin)){Copy-Item -LiteralPath "$PSScriptRoot/$name" -Destination $plugin}
}
if((Get-FileHash $plugin).Hash -cne $pin){throw 'Wrong installed QA helper'}
if($Action -ceq 'Travel'){
    if($procs.Count -ne 1){throw 'Expected one isolated Host'}
    $id=$procs[0].Id
    $sample=Get-Content "$root/BepInEx/LogOutput.log"|Where-Object {$_ -match "COLLECTIBLE QA state .*pid=$id .*map=1400 "} | Select-Object -Last 1
    if(!$sample -or $sample -notmatch 'control=True building=6 .*picked=True' -or
       !(Select-String -LiteralPath "$root/BepInEx/LogOutput.log" -Pattern 'FIXTURE READY role=HeroHost' -SimpleMatch -Quiet)){
        throw 'Collect and verify the forest bush before arming travel'
    }
    $path="$root/BepInEx/qa-personal-map-$id.request"
    if((Test-Path $path) -or (Test-Path "$path.consumed")){throw 'Already armed in this process'}
    [IO.File]::WriteAllText("$path.pending",'1400 1100')
    [IO.File]::Move("$path.pending",$path)
}
