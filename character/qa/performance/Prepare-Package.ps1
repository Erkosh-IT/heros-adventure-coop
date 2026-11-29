$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../../..").Path
$out=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin/package/performance").FullName
function CopyPinned([string]$source,[string]$destination,[string]$hash){
    if((Get-FileHash -LiteralPath $source).Hash -ne $hash){throw "Fingerprint mismatch at $source"}
    [void][IO.Directory]::CreateDirectory((Split-Path $destination))
    Copy-Item -LiteralPath $source -Destination $destination -Force
    if((Get-FileHash -LiteralPath $destination).Hash -ne $hash){throw "Copy mismatch at $destination"}
}
$dll='HerosAdventureCoop.Diagnostics.dll'
$old='82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'
$new='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$meter='5A60C5DBE69FF74BBCF570A39C9436F22CCA4F7960986AB7D80437F1E49EBEBC'
CopyPinned "$mod/build/network-0.7.0-offline-tested/$dll" "$out/$old/$dll" $old
CopyPinned "$mod/build/character-0.8.0/$dll" "$out/$new/$dll" $new
CopyPinned "$PSScriptRoot/bin/HeroQa.FrameControl.dll" "$out/HeroQa.FrameControl.dll" $meter
Copy-Item -LiteralPath "$PSScriptRoot/Stage-Stopped.ps1" -Destination $out -Force
$out
