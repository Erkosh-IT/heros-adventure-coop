$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or
   @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Offline disposable guest required'}
$g='C:\HeroDual\Join';$expected=(Get-Content "$PSScriptRoot/npc99.json" -Raw|ConvertFrom-Json).Candidate
if((Get-FileHash "$g/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $expected){throw 'Incorrect Join candidate'}
$end=[datetime]::UtcNow.AddMinutes(3)
do{
    $games=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$g\Wulin.exe")
    $log="$g/BepInEx/LogOutput.log"
    if($games.Count -eq 1 -and (Test-Path $log) -and
       (Select-String -LiteralPath $log -SimpleMatch -Pattern "NAVIGATOR READY role=Join pid=$($games[0].Id)" -Quiet) -and
       (Select-String -LiteralPath $log -SimpleMatch -Pattern "STASH98 QA READY pid=$($games[0].Id) role=Join" -Quiet)){break}
    if([datetime]::UtcNow -gt $end){throw 'No unique ready disposable Join game'}
    Start-Sleep -Milliseconds 500
}while($true)
$id=$games[0].Id
# Arm only normal stock title prompt handling. The navigator independently selects the only valid native Save0.
$prompt="C:\Users\HeroJoin\AppData\Local\HeroCoopQA98\qa-load-$id.request"
if((Test-Path $prompt) -or (Test-Path "$prompt.consumed")){throw 'Join already had a load request'}
[IO.File]::WriteAllText($prompt,'1301')
& "$PSScriptRoot/Navigate-Guest.ps1" -Action load -Role Join -Map 1301
