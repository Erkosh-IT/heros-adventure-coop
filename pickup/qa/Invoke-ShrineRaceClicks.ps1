$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Guest only'}
$release=Get-Content "$PSScriptRoot/character-release.json" -Raw|ConvertFrom-Json
if($release.Case -cne 'Simultaneous' -or !$release.RaceSHA256 -or $release.RelaySHA256){throw 'Expected direct simultaneous shrine run'}
. "$PSScriptRoot/UI.ps1"
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ShrineRaceWindow {
    [StructLayout(LayoutKind.Sequential)] public struct Point{public int x,y;}
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window,IntPtr order,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
}
'@
$point=@{};$processes=@{};$out='C:\HeroResults\race-input.txt'
if(Test-Path $out){throw 'This paired input was already attempted'}
foreach($r in 'Host','Join'){
    $d="C:\HeroDual\$r";$p=@(Get-Process Wulin|Where-Object Path -ceq "$d\Wulin.exe")
    if($p.Count -ne 1){throw 'Expected both games'}
    $processes[$r]=$p[0];$pidRole=$p[0].Id
    $log=Get-Content "$d/BepInEx/LogOutput.log"
    if($r -eq 'Host' -and !($log -match 'SHRINE RACE ready maximumHoldMs=14000 winnerSelection=production')){throw 'The host timing gate is not ready'}
    if($r -eq 'Join' -and $log -match 'SHRINE RACE '){throw 'Unexpected join timing gate'}
    if(!($log -match 'PICKUP LINK actor=\d state phase=Free') -or $log -match 'PICKUP CLICK|PICKUP RESERVED|PICKUP GRANTED|PICKUP EMPTY|SHRINE RACE inconclusive'){throw "Expected untouched ready $r"}
    $current=$log|Where-Object {$_ -match 'SHRINE QA state '}|Select-Object -Last 1
    if($current -notmatch "pid=$pidRole frame=\d+ map=1301 grid=\(1, 5, 0\) item=23204 count=0 story=False control=True building=11 name=xianglu1_2_2 exact=True picked=False .*topLeft=\((\d+),(\d+)\) dimensions=1518x814"){throw "Unexpected $r start point"}
    $point[$r]=@([int]$Matches[1],[int]$Matches[2])
    if($point[$r][0] -ne 983 -or $point[$r][1] -ne 585){throw 'Unexpected untouched shrine camera framing'}
}
try{
    foreach($r in 'Host','Join'){
        $p=$processes[$r];$h=$p.MainWindowHandle
        [void][ShrineRaceWindow]::SetWindowPos($h,[IntPtr](-1),0,0,0,0,0x43)
        try{
            $view=GameWindow $p
            if($view.W -ne 1518 -or $view.H -ne 814){throw 'Wrong client dimensions'}
            $pt=New-Object ShrineRaceWindow+Point;$pt.x=$view.X+$point[$r][0];$pt.y=$view.Y+$point[$r][1]
            [void][HeroDualUI]::SetCursorPos($pt.x,$pt.y);Start-Sleep -Milliseconds 500
            [uint32]$owner=0;$hit=[ShrineRaceWindow]::WindowFromPoint($pt);[void][ShrineRaceWindow]::GetWindowThreadProcessId($hit,[ref]$owner)
            if($owner -ne $p.Id -or [HeroDualUI]::GetForegroundWindow() -ne $h){throw 'Wrong mouse input owner'}
            Picture $p "C:\HeroResults\race-$r-before-click.png"
            "$([datetime]::UtcNow.ToString('o')) $r pid=$owner stock click $($point[$r] -join ',')"|Add-Content $out
            [HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
            try{Start-Sleep -Milliseconds 210}finally{[HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
            Start-Sleep -Milliseconds 300
        }finally{[void][ShrineRaceWindow]::SetWindowPos($h,[IntPtr](-2),0,0,0,0,0x13)}
    }
}catch{$_|Out-String|Add-Content $out;exit 1}
