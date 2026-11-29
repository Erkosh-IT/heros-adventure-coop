# Shared between the read-only offline reference check and guest-only UI actions.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
public static class CharacterMenuImage {
    public static Bitmap Sample(Image src){
        var small=new Bitmap(48,28);
        using(var g=Graphics.FromImage(small)){
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.DrawImage(src,0,0,48,28);
        }
        return small;
    }
    public static Bitmap HudSample(Image src,bool skipIcon){
        double scale=src.Height/814d;
        var region=skipIcon ? new Rectangle(src.Width-(int)(scale*196),(int)(scale*52),(int)(scale*171),(int)(scale*52)) :
            new Rectangle(0,(int)(scale*54),(int)(scale*205),(int)(scale*45));
        var small=new Bitmap(48,28);
        using(var g=Graphics.FromImage(small)){
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            g.DrawImage(src,new Rectangle(0,0,48,28),region,GraphicsUnit.Pixel);
        }
        return small;
    }
    public static double Distance(Bitmap a,Bitmap b){
        long sum=0;
        for(int y=0;y<28;y++) for(int x=0;x<48;x++){
            Color p=a.GetPixel(x,y),q=b.GetPixel(x,y);
            sum+=Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);
        }
        return sum/(48d*28*3);
    }
}
'@
function ExportMenuReferences($source,$dest){
    [void][IO.Directory]::CreateDirectory($dest)
    $set=[ordered]@{announcement='006-Host';title='007-Host';difficulty='008-Host';character='010-Host';confirm='012-Join';name='014-Host'}
    foreach($state in $set.Keys){
        $file=Join-Path $source ($set[$state]+'.png')
        $image=[Drawing.Image]::FromFile($file)
        try{
            $thumb=[CharacterMenuImage]::Sample($image)
            try{$thumb.Save("$dest/$state.png",[Drawing.Imaging.ImageFormat]::Png)}finally{$thumb.Dispose()}
        }finally{$image.Dispose()}
    }
    foreach($ref in @(@('skip-icon','015-Host',$true),@('roaming-hud','024-Host',$false))){
        $image=[Drawing.Image]::FromFile((Join-Path $source ($ref[1]+'.png')))
        try{
            $small=[CharacterMenuImage]::HudSample($image,$ref[2])
            try{$small.Save("$dest/$($ref[0]).png",[Drawing.Imaging.ImageFormat]::Png)}finally{$small.Dispose()}
        }finally{$image.Dispose()}
    }
}
function ClassifyMenu($frame,$refs){
    $sample=[CharacterMenuImage]::Sample($frame)
    try{
        $scores=@(foreach($ref in Get-ChildItem -LiteralPath $refs -Filter '*.png'|Where-Object BaseName -notin 'skip-icon','roaming-hud'){
            $small=[Drawing.Bitmap]::new($ref.FullName)
            try{[pscustomobject]@{State=$ref.BaseName;Distance=[CharacterMenuImage]::Distance($sample,$small)}}finally{$small.Dispose()}
        })
        $best=@($scores|Sort-Object Distance)
        if($best.Count -lt 2 -or $best[0].Distance -gt 17 -or $best[1].Distance-$best[0].Distance -lt 1.1){return 'unknown'}
        $best[0].State
    }finally{$sample.Dispose()}
}
function GameFrame($p){
    $w=GameWindow $p;$image=[Drawing.Bitmap]::new($w.W,$w.H);$graphics=[Drawing.Graphics]::FromImage($image)
    try{
        $graphics.CopyFromScreen($w.X,$w.Y,0,0,$image.Size)
        return $image
    }catch{$image.Dispose();throw}finally{$graphics.Dispose()}
}
function CaptureBurst($p,$tag){
    $clock=[Diagnostics.Stopwatch]::StartNew();$times=@();$images=@()
    try{
        for($i=0;$i -lt 8;$i++){
            $sleep=($i*120)-$clock.ElapsedMilliseconds
            if($sleep -gt 0){Start-Sleep -Milliseconds $sleep}
            $image=GameFrame $p
            $times += [pscustomobject]@{Frame=$i;ElapsedMs=$clock.ElapsedMilliseconds;Utc=[DateTime]::UtcNow.ToString('o')}
            $images += $image
        }
        for($i=0;$i -lt $images.Count;$i++){$images[$i].Save("$tag-$i.png",[Drawing.Imaging.ImageFormat]::Png)}
        $times|ConvertTo-Json|Set-Content "$tag-burst.json"
    }finally{foreach($image in $images){$image.Dispose()}}
}
function MeasureGame($p,$file){
    $p.Refresh();$start=$p.TotalProcessorTime.TotalSeconds;$clock=[Diagnostics.Stopwatch]::StartNew()
    $workingSet=$p.WorkingSet64;Start-Sleep -Seconds 5;$p.Refresh()
    [pscustomobject]@{Process=$p.Id;Utc=[DateTime]::UtcNow.ToString('o');WallSeconds=$clock.Elapsed.TotalSeconds;CPUSeconds=$p.TotalProcessorTime.TotalSeconds-$start;WorkingSetStart=$workingSet;WorkingSetEnd=$p.WorkingSet64;Responding=$p.Responding}|ConvertTo-Json|Set-Content $file
}
function ReferenceClick($p,$w,$h,$x,$y){
    $scale=$h/814
    $px=[int]($w/2+($x-759)*$scale);$py=[int]($y*$scale)
    ClickGame $p $px $py
}
function StartNewCharacter($p,$tag){
    $until=(Get-Date).AddSeconds(65);$unknown=0
    while((Get-Date) -lt $until){
        $frame=GameFrame $p
        try{
            $state=ClassifyMenu $frame 'C:\HeroSmoke\menu-references'
            $w=$frame.Width;$h=$frame.Height
            "$([DateTime]::UtcNow.ToString('o')) $state"|Add-Content "$tag-menu.txt"
            if($state -eq 'unknown'){$unknown++}else{$unknown=0}
            if($unknown -ge 3){$frame.Save("$tag-unrecognized.png");throw 'Unrecognized menu. Inspect the preserved game frame.'}
        }finally{$frame.Dispose()}
        switch($state){
            'announcement' {
                ReferenceClick $p $w $h 1200 210
                Start-Sleep -Milliseconds 750
                # The English first-run notice can intercept the patch-note close.
                ReferenceClick $p $w $h 758 574
            }
            'title' {ReferenceClick $p $w $h 1012 426}
            'difficulty' {ReferenceClick $p $w $h 320 255;Start-Sleep -Milliseconds 400;ReferenceClick $p $w $h 1437 716}
            'character' {ReferenceClick $p $w $h 1400 723}
            'confirm' {ReferenceClick $p $w $h 665 496}
            'name' {ReferenceClick $p $w $h 754 600;Start-Sleep -Seconds 2;Picture $p "$tag-start.png";return}
        }
        Start-Sleep -Milliseconds 1000
    }
    throw 'New character menu timeout'
}
function OpeningState($frame,$refs){
    foreach($ref in 'roaming-hud','skip-icon'){
        $sample=[CharacterMenuImage]::HudSample($frame,$ref -eq 'skip-icon')
        $small=[Drawing.Bitmap]::new("$refs/$ref.png")
        try{
            $distance=[CharacterMenuImage]::Distance($sample,$small)
            if($distance -lt 11){return $ref}
        }finally{$small.Dispose();$sample.Dispose()}
    }
    return 'unknown'
}
function PlayOpening($p,$tag){
    $until=(Get-Date).AddSeconds(110);$skippedMovie=$false
    while((Get-Date) -lt $until){
        $frame=GameFrame $p
        try{
            $state=OpeningState $frame 'C:\HeroSmoke\menu-references'
            "$([DateTime]::UtcNow.ToString('o')) $state"|Add-Content "$tag-opening.txt"
            if($state -eq 'roaming-hud'){$frame.Save("$tag-roaming.png",[Drawing.Imaging.ImageFormat]::Png);return}
        }finally{$frame.Dispose()}
        if($state -eq 'skip-icon'){
            if(!$skippedMovie){KeyGame $p 27 650;$skippedMovie=$true}else{KeyGame $p 32 160}
        }
        Start-Sleep -Milliseconds 450
    }
    Picture $p "$tag-unrecognized.png"
    throw 'Opening timeout. Inspect the game frame.'
}
