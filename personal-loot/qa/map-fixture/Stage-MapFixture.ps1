param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot/../../../build").Path
$root=(Resolve-Path -LiteralPath $Run).Path
if((Split-Path $root) -ne $build -or (Split-Path $root -Leaf) -cnotmatch '^thelastgame-dual-[0-9a-f]{10}$'){
    throw 'Expected prepared local lab'
}
$control="$root/control"
$manifest=Get-Content "$control/recovery-lab.json" -Raw|ConvertFrom-Json
$production='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
if($manifest.Scope -cne 'TheLastGame GSE 0.9.3 disposable personal loot' -or $manifest.Candidate -cne $production -or
    (Get-FileHash "$root/Dual.wsb").Hash -cne $manifest.WSBSHA256 -or
    (Get-FileHash "$root/release/HerosAdventureCoop.Diagnostics.dll").Hash -cne $production -or
    (Test-Path "$root/results/done.txt")){throw 'Unexpected personal-loot lab'}
$pin='FBF8CCED90F5C691A51A2E3C6B147C804130BCE93BB09A4037B723E7742A7BA3'
$name='HerosAdventureCoop.QA.ForestExit.dll'
if((Get-FileHash "$PSScriptRoot/bin/$name").Hash -cne $pin){throw 'Unexpected QA build'}
foreach($source in "$PSScriptRoot/bin/$name","$PSScriptRoot/ForestExit-Guest.ps1"){
    $dest=Join-Path $control (Split-Path $source -Leaf)
    if(!(Test-Path $dest)){Copy-Item -LiteralPath $source -Destination $dest}
    if((Get-FileHash $dest).Hash -cne (Get-FileHash $source).Hash){throw "Different helper already staged: $dest"}
}
$marker="$control/personal-map-sha256.txt"
if(!(Test-Path $marker)){$pin|Set-Content $marker}
if((Get-Content $marker -Raw).Trim() -cne $pin){throw 'QA fixture marker differs'}
Get-FileHash "$control/$name"
