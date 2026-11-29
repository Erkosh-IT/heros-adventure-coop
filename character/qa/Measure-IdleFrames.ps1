param([Parameter(Mandatory)][string]$GameLog,[Parameter(Mandatory)][string]$CaptureDirectory)
$ErrorActionPreference='Stop'
$frames=@(& "$PSScriptRoot/Read-CharacterFrames.ps1" -GameLog $GameLog -CaptureDirectory $CaptureDirectory|Where-Object Mode -eq 'idle')
Add-Type -AssemblyName System.Drawing
if(!('HeroCoopCharacterQA.CharacterPixels' -as [type])){Add-Type -Path "$PSScriptRoot/CharacterPixels.cs" -ReferencedAssemblies System.Drawing}
foreach($first in $frames){
    foreach($second in $frames){
        if($first.Path -ge $second.Path -or $first.Generation -ne $second.Generation -or $first.Map -ne $second.Map -or
            $first.Face -ne $second.Face -or $first.Clip -ne $second.Clip -or
            $first.Foot -ne $second.Foot -or $first.RemoteGrid -ne $second.RemoteGrid){continue}
        $aa=[int[]]$first.Box.Split(',');$bb=[int[]]$second.Box.Split(',')
        $rectA=[Drawing.Rectangle]::new($aa[0],$aa[1],$aa[2],$aa[3]);$rectB=[Drawing.Rectangle]::new($bb[0],$bb[1],$bb[2],$bb[3])
        $box=[Drawing.Rectangle]::Union($rectA,$rectB)
        $a=[Drawing.Bitmap]::new($first.Path)
        try{
            $b=[Drawing.Bitmap]::new($second.Path)
            try{$counts=[HeroCoopCharacterQA.CharacterPixels]::FixedRegionChanges($a,$b,$box)}finally{$b.Dispose()}
        }finally{$a.Dispose()}
        $inside=$counts[0]/[double]$counts[1];$outside=$counts[2]/[double][Math]::Max(1,$counts[3])
        $interval=if($null -ne $first.Time -and $null -ne $second.Time){[math]::Abs($second.Time-$first.Time)}
        $sameSprite=$first.SpriteId -eq $second.SpriteId
        $status=if(!$sameSprite -and $counts[0] -ge 65 -and $inside -gt 0.008 -and $outside -lt 0.018 -and $inside -gt 4*$outside){'LOCALIZED_CHANGE'}
            elseif($sameSprite -and $first.NativeKeys -eq 1 -and $second.NativeKeys -eq 1 -and $null -ne $interval -and $interval -ge 0.75 -and $inside -le 0.006 -and $outside -le 0.018){'STABLE_SINGLE_POSE'}else{'INCONCLUSIVE'}
        [pscustomobject]@{Status=$status;ElapsedSeconds=$interval
            Map=$first.Map;Generation=$first.Generation;Grid=$first.RemoteGrid;Foot=$first.Foot;Face=$first.Face;Clip=$first.Clip
            First=$first.Path;Second=$second.Path;FirstSprite=$first.Sprite;SecondSprite=$second.Sprite;BodyChanged=$counts[0];BodyArea=$counts[1];RingChanged=$counts[2];RingArea=$counts[3]}
    }
}
