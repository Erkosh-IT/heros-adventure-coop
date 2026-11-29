param([ValidateSet('Host','Join')][string]$Role,[string]$Destination)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or
 $Destination -cnotmatch '^C:\\HeroResults\\npc99-[0-9]{3}-(Host|Join)$' -or $Matches[1] -cne $Role){throw 'Invalid guest evidence target'}
$p=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "C:\HeroDual\$Role\Wulin.exe")
if($p.Count -ne 1){return}
$addresses=@(netstat.exe -ano -p udp |Where-Object {$_ -match ("\s"+$p[0].Id+'\s*$') -and $_ -match '127\.0\.0\.1:'})
@{Role=$Role;Process=$p[0].Id;LoopbackBindings=$addresses;UTC=[datetime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content "$Destination/process-udp.json"
$log="C:\Users\Hero$Role\AppData\LocalLow\DefaultCompany\Wulin\Player.log"
if(Test-Path $log){
 $sample=@(Select-String -Path $log -Pattern 'BattleClock|HeroCoopBattleClock|BATTLE100|Tick|Il2CppException' -ErrorAction SilentlyContinue|Select-Object -Last 35|ForEach-Object {$_.Line})
 $sample|Set-Content "$Destination/unity-battle-lines.txt"
}
