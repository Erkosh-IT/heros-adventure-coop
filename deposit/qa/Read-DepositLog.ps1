$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Disposable guest required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit'){throw 'Wrong lab'}
$base='C:\HeroDual\Host\BepInEx'
if((Get-FileHash "$base/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Pin mismatch'}
Get-Content "$base/LogOutput.log" | Where-Object {$_ -cmatch ' (DEPOSIT|NAVIGATOR|STASH VIEW) '} | Select-Object -Last 16 |Set-Content 'C:\HeroResults\live-deposit.txt' -Encoding UTF8
