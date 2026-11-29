param([ValidateSet('Host','Join')][string]$Role,[int]$Attempt)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroDual' -or $env:USERNAME -ne "Hero$Role"){throw 'Wrong test identity'}
$game="C:\HeroDual\$Role";$profile=[Environment]::GetFolderPath('UserProfile')
try{
    $principal=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Game account is elevated'}
    if($profile -ne "C:\Users\Hero$Role" -or [Environment]::GetFolderPath('ApplicationData') -ne "$profile\AppData\Roaming"){throw 'Wrong known folders'}
    if($env:HERO_COOP_VISUAL_SMOKE -eq '1'){throw 'Offline smoke flag active'}
    $env:HERO_COOP_ISOLATION_ROOT=$profile
    if($Attempt -eq 1 -and (Test-Path 'C:\HeroDual\test-slots')){
        & "$PSScriptRoot\Restore-TestSlot.ps1" -Role $Role
    }
    $p=Start-Process -FilePath "$game\Wulin.exe" -WorkingDirectory $game -ArgumentList "-screen-fullscreen 0 -screen-width 960 -screen-height 540 -runInBackground -logFile unity-$Attempt.log" -PassThru
    $null=$p.Handle
    @{PID=$p.Id;Profile=$profile;Account=$env:USERNAME;Attempt=$Attempt;StartedUtc=[datetime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content "$game\process-$Attempt.json"
    $p.WaitForExit()
    "exit=$($p.ExitCode) utc=$([datetime]::UtcNow.ToString('o'))"|Set-Content "$game\exit-$Attempt.txt"
}catch{$_|Out-String|Set-Content "$game\player-error-$Attempt.txt"}
