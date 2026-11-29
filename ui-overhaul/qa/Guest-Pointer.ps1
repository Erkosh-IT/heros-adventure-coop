param()
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke'){throw 'Offline test guest only'}
$folder='C:\Users\HeroJoin\AppData\Local\HeroCoopQA99'
while(!(Test-Path 'C:\HeroResults\done.txt')){
 $request="$folder/ui-click-request"
 if(!(Test-Path $request)){Start-Sleep -Milliseconds 120;continue}
 try{
  $p=Get-Content $request -Raw|ConvertFrom-Json
  $target=Get-Process -Id $p.PID
  if($target.Path -cne 'C:\HeroDual\Join\Wulin.exe'){throw 'Wrong test process'}
  & "$PSScriptRoot/Press-Game.ps1" -Role Join -X $p.X -Y $p.Y
  $done=[string]$p.Serial
 }catch{$done=$_.Exception.Message}
 [IO.File]::Delete($request)
 [IO.File]::WriteAllText("$folder/ui-click-done.tmp",$done)
 [IO.File]::Move("$folder/ui-click-done.tmp","$folder/ui-click-done")
 "$($p|ConvertTo-Json -Compress) $done"|Add-Content 'C:\HeroResults\ui-pointer.txt'
}
