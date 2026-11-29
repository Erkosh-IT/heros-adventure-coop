[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FirstPng,
    [Parameter(Mandatory)][string]$BackgroundPng,
    [Parameter(Mandatory)][ValidatePattern('^\d+,\d+,\d+,\d+$')][string]$FirstBox,
    [Parameter(Mandatory)][ValidatePattern('^\d+,\d+$')][string]$FirstFoot,
    [string]$SecondPng,
    [string]$SecondBackgroundPng,
    [ValidatePattern('^\d+,\d+,\d+,\d+$')][string]$SecondBox,
    [ValidatePattern('^\d+,\d+$')][string]$SecondFoot,
    [ValidateSet('Visible','ChangedPose','SamePose')][string]$Expectation='Visible'
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
if(!('HeroCoopCharacterQA.CharacterPixels' -as [type])){
    Add-Type -Path (Join-Path $PSScriptRoot 'CharacterPixels.cs') -ReferencedAssemblies System.Drawing
}
function Measure-Body([string]$png,[string]$background,[string]$bounds,[string]$anchor) {
    $boxValues = [int[]]($bounds -split ',')
    $footValues = [int[]]($anchor -split ',')
    $box = [Drawing.Rectangle]::new($boxValues[0],$boxValues[1],$boxValues[2],$boxValues[3])
    $foot = [Drawing.Point]::new($footValues[0],$footValues[1])
    $a = [Drawing.Bitmap]::new((Resolve-Path -LiteralPath $png).Path)
    try {
        $b = [Drawing.Bitmap]::new((Resolve-Path -LiteralPath $background).Path)
        try { [HeroCoopCharacterQA.CharacterPixels]::Measure($a,$b,$box,$foot) }
        finally {$b.Dispose()}
    } finally {$a.Dispose()}
}
function Describe-Body($body) {
    [pscustomobject]@{ Pixels=$body.Pixels; ColorBins=$body.ColorBins; ComponentWidth=$body.Width
        ComponentHeight=$body.Height; Left=$body.Left; Top=$body.Top; Center=($body.CenterOfMass.X.ToString()+','+$body.CenterOfMass.Y)
        BottomFromFoot=$body.BottomFromFoot; StableScenery=[Math]::Round($body.SceneAgreement,3) }
}
$first=Measure-Body $FirstPng $BackgroundPng $FirstBox $FirstFoot
if(![HeroCoopCharacterQA.CharacterPixels]::HasBody($first)){
    throw "No qualifying multicolor body at the first location: pixels=$($first.Pixels) colors=$($first.ColorBins) size=$($first.Width)x$($first.Height)."
}
$result=[ordered]@{Measurement=$Expectation; FirstPng=$FirstPng; FirstBox=$FirstBox; FirstFoot=$FirstFoot
    FirstBackground=$BackgroundPng; First=(Describe-Body $first)}
if($Expectation -ne 'Visible'){
    if(!$SecondPng -or !$SecondBox -or !$SecondFoot){throw 'Supply the second frame, bounds and anchor.'}
    if(!$SecondBackgroundPng){$SecondBackgroundPng=$BackgroundPng}
    $second=Measure-Body $SecondPng $SecondBackgroundPng $SecondBox $SecondFoot
    $score=[HeroCoopCharacterQA.CharacterPixels]::PoseDifference($first,$second)
    if($Expectation -eq 'ChangedPose' -and $score -lt 0.10){throw "Insufficient change after aligning the sprite: $score"}
    if($Expectation -eq 'SamePose' -and $score -gt 0.06){throw "Interior pixels differ after alignment: $score"}
    $result.SecondPng=$SecondPng;$result.SecondBox=$SecondBox;$result.SecondFoot=$SecondFoot
    $result.SecondBackground=$SecondBackgroundPng;$result.Second=Describe-Body $second
    $result.AlignedInteriorDifference=[Math]::Round($score,4)
}
$result.Status='PASS'
[pscustomobject]$result
