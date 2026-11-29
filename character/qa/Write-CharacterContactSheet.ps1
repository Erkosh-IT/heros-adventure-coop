param([Parameter(Mandatory)][string]$GameLog,[Parameter(Mandatory)][string]$CaptureDirectory,
      [Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$frames=@(& "$PSScriptRoot/Read-CharacterFrames.ps1" -GameLog $GameLog -CaptureDirectory $CaptureDirectory)
if(!$frames.Count -or $frames.Count -gt 24){throw 'Expected 1..24 actual telemetry-linked frames'}
Add-Type -AssemblyName System.Drawing
$cell=308;$rowHeight=192;$cols=[Math]::Min(3,$frames.Count);$rows=[Math]::Ceiling($frames.Count/$cols)
$out=[Drawing.Bitmap]::new($cols*$cell,[int]$rows*$rowHeight)
$g=[Drawing.Graphics]::FromImage($out);$font=[Drawing.Font]::new('Segoe UI',9)
try{
    $g.Clear([Drawing.Color]::FromArgb(26,28,32))
    for($n=0;$n -lt $frames.Count;$n++){
        $f=$frames[$n];$x=[int](($n%$cols)*$cell);$y=[int]([Math]::Floor($n/$cols)*$rowHeight)
        $img=[Drawing.Bitmap]::new($f.Path)
        try{
            $g.DrawString(([IO.Path]::GetFileNameWithoutExtension($f.Path)+'   '+$f.Sprite),$font,[Drawing.Brushes]::White,$x+2,$y+2)
            $g.DrawString('Local',$font,[Drawing.Brushes]::Silver,$x+6,$y+21)
            $g.DrawString('Remote',$font,[Drawing.Brushes]::Silver,$x+156,$y+21)
            foreach($index in 0,1){
                $spec=if($index -eq 0){$f.LocalBox}else{$f.Box}
                $v=[int[]]$spec.Split(',');if($v[2] -le 0 -or $v[3] -le 0){continue}
                $src=[Drawing.Rectangle]::new($v[0],$v[1],$v[2],$v[3])
                $scale=[Math]::Min(142.0/$src.Width,145.0/$src.Height)
                $dest=[Drawing.Rectangle]::new($x+6+$index*150,$y+42,[int]($scale*$src.Width),[int]($scale*$src.Height))
                $g.DrawImage($img,$dest,$src,[Drawing.GraphicsUnit]::Pixel)
            }
        }finally{$img.Dispose()}
    }
    $out.Save([IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)),[Drawing.Imaging.ImageFormat]::Png)
}finally{$g.Dispose();$font.Dispose();$out.Dispose()}
