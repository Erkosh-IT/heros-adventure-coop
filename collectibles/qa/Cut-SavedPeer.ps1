param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'Disposable collectible lab only'}
$game="C:\HeroDual\$Role"
$launch=Get-ChildItem "$game/process-*.json" -File|Sort-Object LastWriteTimeUtc -Descending|Select-Object -First 1
$row=Get-Content $launch.FullName -Raw|ConvertFrom-Json
if($row.Account -cne "Hero$Role" -or $row.Profile -cne "C:\Users\Hero$Role"){throw 'Wrong launched account'}
$gameProcess=Get-Process -Id $row.PID
if($gameProcess.Path -ine "$game\Wulin.exe" -or (Get-FileHash "$game/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne (Get-Content "$PSScriptRoot/collectible-candidate.json" -Raw|ConvertFrom-Json).Candidate){throw 'Wrong launched process or candidate'}
$save=Get-Content "C:\HeroResults\native-save-$Role-$($row.PID).json" -Raw|ConvertFrom-Json
$slot="$($row.Profile)\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0\SaveObjectMapManager.save"
if($save.PID -ne $row.PID -or $save.Role -cne $Role -or $save.BeforeMapSHA256 -ceq $save.AfterMapSHA256 -or (Get-FileHash $slot).Hash -cne $save.AfterMapSHA256){throw 'Same-process native save hash needed'}
$out="C:\HeroResults\cut-after-native-save-$Role-$($row.PID).json"
if(Test-Path $out){throw 'Termination already recorded'}
$null=$gameProcess.Handle
$gameProcess.Kill()
if(!$gameProcess.WaitForExit(15000)){throw 'No termination observed'}
[pscustomobject]@{Role=$Role;PID=$row.PID;ExitCode=$gameProcess.ExitCode;Map=$save.Map;Building=$save.Building;MapSaveSHA256=$save.AfterMapSHA256;Utc=[datetime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content $out
