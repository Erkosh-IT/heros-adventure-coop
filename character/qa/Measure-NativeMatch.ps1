[CmdletBinding(DefaultParameterSetName='Background')]
param([Parameter(Mandatory)][string]$NativePng,[Parameter(Mandatory,ParameterSetName='Background')][string]$NativeBackground,
    [Parameter(Mandatory,ParameterSetName='Background')][ValidatePattern('^\d+,\d+,\d+,\d+$')][string]$NativeBox,
    [Parameter(Mandatory,ParameterSetName='Standing')][switch]$StandingInterior,
    [Parameter(Mandatory)][ValidatePattern('^\d+,\d+$')][string]$NativeFoot,
    [Parameter(Mandatory)][string]$ReceiverPng,[Parameter(Mandatory)][ValidatePattern('^\d+,\d+$')][string]$ReceiverFoot,
    [switch]$Mirror)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
if(!('HeroCoopCharacterQA.CharacterPixels' -as [type])){Add-Type -Path "$PSScriptRoot/CharacterPixels.cs" -ReferencedAssemblies System.Drawing}
$nf=[int[]]$NativeFoot.Split(',');$rf=[int[]]$ReceiverFoot.Split(',')
$point=[Drawing.Point]::new($nf[0],$nf[1])
$images=@()
try{
    foreach($name in $NativePng,$ReceiverPng){$images+=[Drawing.Bitmap]::new((Resolve-Path -LiteralPath $name).Path)}
    if($StandingInterior){
        $width=74
        $body=[HeroCoopCharacterQA.CharacterPixels]::StandingInterior($images[0],$point)
    }else{
        $area=[int[]]$NativeBox.Split(',');$width=$area[2]
        $rect=[Drawing.Rectangle]::new($area[0],$area[1],$width,$area[3])
        $images+=[Drawing.Bitmap]::new((Resolve-Path -LiteralPath $NativeBackground).Path)
        $body=[HeroCoopCharacterQA.CharacterPixels]::Measure($images[0],$images[2],$rect,$point)
        if(![HeroCoopCharacterQA.CharacterPixels]::HasBody($body)){throw 'Native template lacks a visible textured foreground'}
    }
    $m=[HeroCoopCharacterQA.CharacterPixels]::MatchNative($body,$images[1],[Drawing.Point]::new($rf[0],$rf[1]),[bool]$Mirror)
    $controls=@()
    foreach($sign in -1,1){$x=$rf[0]+$sign*($width+8);if($x-$width -ge 0 -and $x+$width -lt $images[1].Width){
        $z=[HeroCoopCharacterQA.CharacterPixels]::MatchNative($body,$images[1],[Drawing.Point]::new($x,$rf[1]),[bool]$Mirror)
        $controls+=$z[0]
    }}
    if(!$controls.Count){throw 'No on-screen displaced control position'}
    $max=($controls|Measure-Object -Maximum).Maximum
    [pscustomobject]@{Status=$(if($m[0] -ge 0.83 -and $m[0]-$max -ge 0.20){'NATIVE_TEXTURE_MATCH'}else{'INCONCLUSIVE'})
        Receiver=$ReceiverPng;ReceiverFoot=$ReceiverFoot;Mirror=[bool]$Mirror;Native=$NativePng;Background=$NativeBackground
        InteriorSamples=$m[1];Correlation=[Math]::Round($m[0],4);BestDisplacedControl=[Math]::Round($max,4)
        AlignmentDx=$m[2];AlignmentDy=$m[3]}
}finally{foreach($image in $images){$image.Dispose()}}
