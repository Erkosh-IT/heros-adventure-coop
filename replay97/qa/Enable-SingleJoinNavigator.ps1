param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne "$mod\build" -or !(Test-Path "$r/physical-boot.json")){throw 'Disposable dual lab required'}
$p="$r/control/Open-Checkpoint92.ps1"
if((Get-FileHash $p).Hash -cne 'B76DB6F11E2AB233694E9F360D99A148D243C1890A4A591F24A0C8F8E28CB70A'){throw 'Unknown checkpoint navigator'}
$s=[IO.File]::ReadAllText($p)
# During the zero-pill observation the verified Host was closed. Keep the per-PID target
# window and pixel checks. Only suppress arranging a second window when no Host process exists.
$s=$s.Replace('if(!$p.MainWindowHandle -or !$q.MainWindowHandle)', 'if(!$p.MainWindowHandle -or (!$q.MainWindowHandle -and ($which -cne ''Join'' -or $Role -cne ''Join'' -or $q)))')
foreach($code in 6,9){
    $arrange="[void][HeroDualUI]::ShowWindowAsync(`$otherWindow,$code)"
    $s=$s.Replace($arrange,('if($otherWindow){'+$arrange+'}'))
}
Copy-Item $p "$r/Open-Checkpoint92-before-single.ps1"
[IO.File]::WriteAllText($p,$s,[Text.UTF8Encoding]::new($true))
