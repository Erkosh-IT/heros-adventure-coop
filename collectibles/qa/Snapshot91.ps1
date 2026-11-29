$ErrorActionPreference='Stop'
if($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke'){throw 'Isolated controller required'}
. "$PSScriptRoot/UI.ps1"
$out='C:\HeroResults'
foreach($role in 'Host','Join'){
    $game="C:\HeroDual\$role"
    $row=Get-ChildItem "$game/process-*.json"|Sort-Object LastWriteTime -Descending|Select-Object -First 1
    $p=Get-Process -Id (Get-Content $row.FullName -Raw|ConvertFrom-Json).PID
    $p|Select-Object Id,Path,MainWindowHandle,Responding|Out-String|Set-Content "$out/live-$role.txt"
    if($p.Path -ine "$game\Wulin.exe"){throw "Wrong $role process"}
    Get-Content "$game/BepInEx/LogOutput.log" -Tail 100|Set-Content "$out/live-$role.log"
    & "$PSScriptRoot/Focus.ps1" -Role $role
    try{$w=GameWindow $p;$w|Out-String|Add-Content "$out/live-$role.txt";Picture $p "$out/live-$role.png"}catch{$_|Out-String|Add-Content "$out/live-$role.txt"}
}
