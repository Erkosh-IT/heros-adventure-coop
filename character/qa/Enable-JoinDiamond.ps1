param([switch]$Disable)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Sandbox only'}
if(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -eq 'C:\HeroDual\Join\Wulin.exe'){throw 'Close Join before changing its test configuration'}
$file='C:\HeroDual\Join\BepInEx\config\local.herosadventure.coop.diagnostics.cfg'
$cfg=[IO.File]::ReadAllText($file)
if($cfg -notmatch '(?im)^Mode\s*=\s*Join\s*$' -or $cfg -notmatch '(?m)^IPv4 = 127\.0\.0\.1\s*$'){throw 'Expected isolated loopback Join configuration'}
$state=(!$Disable).ToString().ToLowerInvariant()
$find=[regex]'(?im)^DebugDiamond[ \t]*=[ \t]*(true|false)[ \t]*(?=\r?$)'
if($find.Matches($cfg).Count -ne 1){throw 'Expected exactly one debug diamond setting'}
[IO.File]::WriteAllText($file,$find.Replace($cfg,"DebugDiamond = $state"),[Text.UTF8Encoding]::new($false))
"$([DateTime]::UtcNow.ToString('o')) Join DebugDiamond=$state after close."|Add-Content 'C:\HeroResults\join-overlay-change.txt'
