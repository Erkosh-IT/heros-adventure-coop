param([string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if(!$EvidenceDirectory){$EvidenceDirectory="$mod/build/character-pixel-tests-$([guid]::NewGuid().ToString('N').Substring(0,10))"}
$dir=New-Item -ItemType Directory -Path $EvidenceDirectory
$script="$PSScriptRoot/Measure-Character.ps1"
$old="$mod/build/thelastgame-dual-dd55a43595/results"
$passed=[Collections.Generic.List[string]]::new()
function Expect-Reject([scriptblock]$action,[string]$message,[string]$label){
    try{& $action | Out-Null}catch{if($_.Exception.GetBaseException().Message -notlike $message){throw};$passed.Add($label);return}
    throw "Expected rejection: $label"
}
$actual=& $script -FirstPng "$old/029-Host.png" -BackgroundPng "$old/030-Host.png" -FirstBox '456,347,61,149' -FirstFoot '492,488'
$passed.Add("real 0.7.0 native character positive control, $($actual.First.Pixels) pixels, $($actual.First.ColorBins) color bins")
Expect-Reject {& $script -FirstPng "$old/029-Join.png" -BackgroundPng "$old/030-Join.png" -FirstBox '391,381,67,105' -FirstFoot '425,454'} 'No qualifying multicolor*' 'real cyan diamond alone rejected'
Add-Type -AssemblyName System.Drawing
$bg=[Drawing.Bitmap]::new(500,340)
try{
    for($y=0;$y -lt $bg.Height;$y++) { for($x=0;$x -lt $bg.Width;$x++){
        $n=if(([int][Math]::Floor($x/6)+[int][Math]::Floor($y/6))%2){24}else{58}
        $bg.SetPixel($x,$y,[Drawing.Color]::FromArgb($n,$n,$n+10))
    }}
    $bg.Save("$dir/background.png")
    foreach($state in 'rest','translated','changed'){
        $img=$bg.Clone();$x0=if($state -eq 'rest'){154}else{238}
        try {
            for($y=0;$y -lt 58;$y++){for($x=0;$x -lt 26;$x++){
                $v=if($state -eq 'changed' -and $y -gt 18){(3+$x+2*$y)%11}else{($x+2*$y)%11}
                $img.SetPixel(($x0+$x),(146+$y),[Drawing.Color]::FromArgb(80+$v*12,180-$v*12,30+$v*7))
            }}
            $img.Save("$dir/$state.png")
        } finally {$img.Dispose()}
    }
}finally{$bg.Dispose()}
$pair=@{FirstPng="$dir/rest.png";BackgroundPng="$dir/background.png";FirstBox='150,140,45,78';FirstFoot='167,204';SecondBox='232,140,45,78';SecondFoot='251,204'}
& $script @pair -SecondPng "$dir/translated.png" -Expectation SamePose|Out-Null
$passed.Add('translation of a static cutout retains the same pose')
Expect-Reject {& $script @pair -SecondPng "$dir/translated.png" -Expectation ChangedPose} 'Insufficient change*' 'translated static cutout rejected as animation'
& $script @pair -SecondPng "$dir/changed.png" -Expectation ChangedPose|Out-Null
$passed.Add('different registered textures detected')
Expect-Reject {& $script @pair -SecondPng "$dir/changed.png" -Expectation SamePose} 'Interior pixels differ*' 'distinct interior textures rejected as identical'
Expect-Reject {& $script -FirstPng "$dir/background.png" -BackgroundPng "$dir/background.png" -FirstBox '150,140,45,78' -FirstFoot '167,204'} 'No qualifying multicolor*' 'identical background rejected'
$passed|ForEach-Object {"PASS $_"}|Tee-Object -FilePath "$dir/controls.log"
"$($passed.Count)/7 character image-detector controls passed. $dir"
