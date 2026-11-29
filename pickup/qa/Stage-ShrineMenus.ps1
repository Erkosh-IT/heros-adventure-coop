param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path $Run).Path;$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if((Split-Path $dir) -ne (Resolve-Path "$mod/build").Path -or
    !(Test-Path "$dir/pickup-dual-preflight.json") -or (Test-Path "$dir/results/done.txt")){throw 'Active prepared pickup fixture required'}
. "$mod/character/qa/Character-Actions.ps1"
$single="$mod/build/thelastgame-dual-62216cf9ff/results"
$menu="$dir/control/shrine-menu"
$null=[IO.Directory]::CreateDirectory($menu)
$refs=@{bulletin="$single/005-Host.png";translation="$mod/build/thelastgame-dual-34a1465198/results/008-Host.png";title="$single/014-Host.png";slot="$single/006-Host.png";write="$single/011-Host.png";overwrite="$single/018-Host.png"}
foreach($key in $refs.Keys){
    $im=[Drawing.Bitmap]::new($refs[$key]);try{
        if($im.Width -ne 1518 -or $im.Height -ne 814){throw 'Unexpected reference image'}
        $sample=[CharacterMenuImage]::Sample($im);try{
            if(Test-Path "$menu/$key.png"){
                $existing=[Drawing.Bitmap]::new("$menu/$key.png");try{if([CharacterMenuImage]::Distance($sample,$existing) -ne 0){throw "Changed $key reference"}}finally{$existing.Dispose()}
            }else{$sample.Save("$menu/$key.png",[Drawing.Imaging.ImageFormat]::Png)}
        }finally{$sample.Dispose()}
    }finally{$im.Dispose()}
}
foreach($file in 'Load-ShrineGuest.ps1','Save-ShrineGuest.ps1'){
    if(Test-Path "$dir/control/$file"){
        if((Get-FileHash "$dir/control/$file").Hash -cne (Get-FileHash "$PSScriptRoot/$file").Hash){throw "Changed staged $file"}
    }else{Copy-Item -LiteralPath "$PSScriptRoot/$file" -Destination "$dir/control"}
}
