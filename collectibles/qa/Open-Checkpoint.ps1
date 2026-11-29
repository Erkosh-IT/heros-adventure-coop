param([ValidateSet('Host','Join','Both')][string]$Role='Both')
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'Disposable collectible lab required'}
. "$PSScriptRoot/UI.ps1"
. "$PSScriptRoot/Character-Actions.ps1"
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CollectibleWindow {
 [StructLayout(LayoutKind.Sequential)]public struct Point{public int X,Y;}
 [DllImport("user32")]public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint flags);
 [DllImport("user32")]public static extern IntPtr WindowFromPoint(Point pt);
 [DllImport("user32")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
}
'@
$refs=@{}
$point=@{coin=@(847,497);bulletin=@(1200,210);translation=@(758,574);title=@(1017,514);slot=@(760,295)}
# Compare opaque UI pixels that stay stable across the title's changing outdoor backdrop.
$landmarks=@{
    coin=@(@(640,482,45,108,135),@(830,482,123,96,57),@(943,502,23,18,16))
    bulletin=@(@(1192,202,205,96,86),@(450,240,23,20,19),@(875,299,39,37,36))
    translation=@(@(450,240,29,27,27),@(729,565,45,108,135),@(943,502,40,38,37))
    title=@(@(943,502,30,32,41),@(875,299,243,239,231),@(420,260,6,3,3))
    slot=@(@(520,202,233,205,143),@(790,201,0,0,0),@(710,145,62,53,45),@(460,300,213,193,155))
}
foreach($kind in $point.Keys){
    $src="$PSScriptRoot/shrine-menu/$kind.png"
    if($kind -eq 'coin' -and !(Test-Path $src)){continue}
    $refs[$kind]=[Drawing.Bitmap]::new($src)
}
try{
    foreach($which in $(if($Role -ceq 'Both'){'Host','Join'}else{$Role})){
        $other=if($which -ceq 'Host'){'Join'}else{'Host'}
        $p=Get-Process Wulin|Where-Object Path -ieq "C:\HeroDual\$which\Wulin.exe"
        $q=Get-Process Wulin|Where-Object Path -ieq "C:\HeroDual\$other\Wulin.exe"
        if(!$p.MainWindowHandle -or !$q.MainWindowHandle){throw 'Both game windows required'}
        $hw=$p.MainWindowHandle;$otherWindow=$q.MainWindowHandle
        $trace="C:\HeroResults\checkpoint-$which-$($p.Id)-$([datetime]::UtcNow.ToString('HHmmss'))";$step=0;$unseen=0
        $startupDeadline=[datetime]::UtcNow.AddSeconds(90)
        try{
            [void][HeroDualUI]::ShowWindowAsync($otherWindow,6)
            [void][HeroDualUI]::ShowWindowAsync($hw,9)
            [void][CollectibleWindow]::SetWindowPos($hw,[IntPtr](-1),0,0,0,0,0x43)
            Start-Sleep -Milliseconds 850
            while($step -lt 12 -and $unseen -lt 12){
                $frame=GameFrame $p
                try{
                    if($frame.Width -ne 1518 -or $frame.Height -ne 814){
                        if([datetime]::UtcNow -gt $startupDeadline){throw 'Stable game resolution was not reached'}
                        Start-Sleep -Seconds 1;continue
                    }
                    $black=$true
                    foreach($xy in @(@(450,240),@(760,400),@(1200,220),@(850,575))){
                        $c=$frame.GetPixel($xy[0],$xy[1]);if($c.R+$c.G+$c.B -gt 9){$black=$false;break}
                    }
                    if($black -and [datetime]::UtcNow -lt $startupDeadline){Start-Sleep -Milliseconds 800;continue}
                    $small=[CharacterMenuImage]::Sample($frame)
                    try{$rank=@(foreach($kind in $refs.Keys){[pscustomobject]@{Name=$kind;Score=[CharacterMenuImage]::Distance($small,$refs[$kind])}})|Sort-Object Score}finally{$small.Dispose()}
                    $detected=@(foreach($k in $landmarks.Keys){
                        $valid=$true
                        foreach($v in $landmarks[$k]){
                            $pixel=$frame.GetPixel($v[0],$v[1])
                            if([math]::Abs([int]$pixel.R-$v[2]) -gt 15 -or [math]::Abs([int]$pixel.G-$v[3]) -gt 15 -or [math]::Abs([int]$pixel.B-$v[4]) -gt 15){$valid=$false;break}
                        }
                        if($valid){$k}
                    })
                    if($detected.Count -eq 1){$kind=$detected[0]}
                    elseif($rank[0].Score -le 13 -and $rank[1].Score-$rank[0].Score -ge 1.5){$kind=$rank[0].Name}
                    else{
                        $unseen++;if($unseen -eq 12){$frame.Save("$trace-unrecognized.png");throw 'Unrecognized title screen'}
                        Start-Sleep -Milliseconds 900;continue
                    }
                    $xy=$point[$kind];$w=GameWindow $p
                    $pt=[CollectibleWindow+Point]::new();$pt.X=$w.X+$xy[0];$pt.Y=$w.Y+$xy[1];[uint32]$owner=0
                    [void][CollectibleWindow]::GetWindowThreadProcessId([CollectibleWindow]::WindowFromPoint($pt),[ref]$owner)
                    if($owner -ne $p.Id){throw 'Different process covers the intended click target'}
                    $step++;$unseen=0;$frame.Save("$trace-$step-$kind.png")
                    "$([datetime]::UtcNow.ToString('o')) pid=$owner step=$step menu=$kind click=$($xy -join ',')"|Add-Content "$trace.txt"
                    ClickGame $p $xy[0] $xy[1]
                    if($kind -ceq 'slot'){break}
                }finally{$frame.Dispose()}
                Start-Sleep -Milliseconds 1500
            }
            if($kind -cne 'slot'){throw 'The named native slot was not clicked'}
        }finally{
            [void][CollectibleWindow]::SetWindowPos($hw,[IntPtr](-2),0,0,0,0,0x13)
            [void][HeroDualUI]::ShowWindowAsync($otherWindow,9)
        }
    }
}finally{foreach($r in $refs.Values){$r.Dispose()}}
