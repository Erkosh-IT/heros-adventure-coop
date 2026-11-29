param([Parameter(Mandatory)][string]$GameLog,[Parameter(Mandatory)][string]$CaptureDirectory,
      [string]$BackgroundPng)
$ErrorActionPreference='Stop'
$frames=@(& "$PSScriptRoot/Read-CharacterFrames.ps1" -GameLog $GameLog -CaptureDirectory $CaptureDirectory|Where-Object Mode -eq 'walk')
foreach($a in $frames){foreach($b in $frames){
    if($a.Path -ge $b.Path -or $a.Generation -ne $b.Generation -or $a.Map -ne $b.Map -or $a.Face -ne $b.Face -or
        $a.Clip -ne $b.Clip -or $a.FlipX -ne $b.FlipX -or $a.SpriteId -eq $b.SpriteId -or $a.LocalGrid -ne $b.LocalGrid -or
        $a.LocalFoot -ne $b.LocalFoot){continue}
    $argsMap=@{FirstPng=$a.Path;FirstBox=$a.Box;FirstFoot=$a.Foot;BackgroundPng=$BackgroundPng
        SecondPng=$b.Path;SecondBox=$b.Box;SecondFoot=$b.Foot;Expectation='ChangedPose'}
    if(!$BackgroundPng){
        # The receiver camera is fixed. At disjoint positions each frame supplies
        # the uncovered scenery at the other frame's character location.
        $v=[int[]]($a.Box -split ','); $w=[int[]]($b.Box -split ',')
        if($v[0] -lt $w[0]+$w[2]+4 -and $w[0] -lt $v[0]+$v[2]+4 -and
           $v[1] -lt $w[1]+$w[3]+4 -and $w[1] -lt $v[1]+$v[3]+4){continue}
        $argsMap.BackgroundPng=$b.Path
        $argsMap.SecondBackgroundPng=$a.Path
    }
    $measurement=$null;$reason=$null
    try{$measurement=& "$PSScriptRoot/Measure-Character.ps1" @argsMap}catch{$reason=$_.Exception.GetBaseException().Message}
    [pscustomobject]@{Status=$(if($measurement){'POSE_PIXEL_CHANGE'}else{'INCONCLUSIVE'})
        Map=$a.Map;Face=$a.Face;Clip=$a.Clip;NativeKeys=$a.NativeKeys;LocalGrid=$a.LocalGrid
        FirstSprite=$a.Sprite;SecondSprite=$b.Sprite;FirstTarget=$a.Target;SecondTarget=$b.Target
        FirstGrid=$a.RemoteGrid;SecondGrid=$b.RemoteGrid;Measurement=$measurement;Reason=$reason}
}}
