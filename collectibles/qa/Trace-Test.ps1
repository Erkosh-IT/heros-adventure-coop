param([ValidateSet('start','stop')][string]$Mode)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Stopped, isolated guest games required'}
$cfg='C:\HeroDual\Join\BepInEx\config\local.herosadventure.coop.diagnostics.cfg'
$from=if($Mode -eq 'start'){32181}else{32182};$to=if($Mode -eq 'start'){32182}else{32181}
$text=[IO.File]::ReadAllText($cfg)
$pattern="(?m)^Port = $from(?=\r?$)"
if([regex]::Matches($text,$pattern).Count -ne 1){throw 'Unexpected game peer port'}
$spec=Get-Content 'C:\HeroSmoke\collectible-stress.json' -Raw|ConvertFrom-Json
if((Get-FileHash 'C:\HeroSmoke\CollectibleRelay.ps1').Hash -cne $spec.RelaySHA256){throw 'Relay pin mismatch'}
$role='C:\HeroDual\Host\BepInEx\plugins\HerosAdventureCoop.QA.ShrineRace.dll'
if($Mode -eq 'start'){
    if(Test-Path $role){
        if((Get-FileHash $role).Hash -cne $spec.RaceSHA256){throw 'Unexpected QA helper'}
        Move-Item -LiteralPath $role -Destination 'C:\HeroDual\race-before-trace.dll'
    }
    [IO.File]::WriteAllText($cfg,[regex]::Replace($text,$pattern,"Port = $to"))
    $relay=Start-Process "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\CollectibleRelay.ps1 -Label forest' -WindowStyle Hidden -PassThru
    $limit=(Get-Date).AddSeconds(30)
    while(!(Test-Path 'C:\HeroDual\collectible-relay-ready-forest')){
        if($relay.HasExited -or (Get-Date) -gt $limit){throw 'Loss relay not ready'};Start-Sleep -Milliseconds 150
    }
    [IO.File]::WriteAllText('C:\HeroDual\checked-collectible-relay.pid',$relay.Id)
}else{
    [IO.File]::WriteAllText('C:\HeroDual\stop-collectible-relay-forest','stop')
    $id=[int](Get-Content 'C:\HeroDual\checked-collectible-relay.pid' -Raw)
    $p=Get-Process -Id $id -ErrorAction SilentlyContinue
    if($p -and !$p.WaitForExit(10000)){throw 'Relay did not flush'}
    [IO.File]::WriteAllText($cfg,[regex]::Replace($text,$pattern,"Port = $to"))
}
