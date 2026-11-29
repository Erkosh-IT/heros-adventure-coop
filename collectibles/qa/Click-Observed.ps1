param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'Disposable lab only'}
. "$PSScriptRoot/UI.ps1"
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ObservedWindow{
 [StructLayout(LayoutKind.Sequential)]public struct Point{public int X,Y;}
 [DllImport("user32")]public static extern bool SetWindowPos(IntPtr h,IntPtr order,int x,int y,int w,int height,uint flags);
 [DllImport("user32")]public static extern IntPtr WindowFromPoint(Point point);
 [DllImport("user32")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
}
'@
$d="C:\HeroDual\$Role";$other=if($Role -eq 'Host'){'Join'}else{'Host'}
$p=Get-Process Wulin|Where-Object Path -ieq "$d\Wulin.exe"
$q=Get-Process Wulin|Where-Object Path -ieq "C:\HeroDual\$other\Wulin.exe"
if(!$p.MainWindowHandle -or !$q.MainWindowHandle){throw 'Expected two native windows'}
$hh=$p.MainWindowHandle;$qh=$q.MainWindowHandle;$id=$p.Id
$state=Get-Content "$d/BepInEx/LogOutput.log"|Where-Object {$_ -cmatch "COLLECTIBLE QA state .* pid=$id "}|Select-Object -Last 1
if($state -notmatch 'map=(?:1301|1400) .*story=False control=True building=(?:11|6) .*exact=True picked=(?:False|True).*topLeft=\((\d+),(\d+)\) dimensions=1518x814'){throw 'No controllable native on-screen target'}
$x=[int]$Matches[1];$y=[int]$Matches[2]
try{
    [void][HeroDualUI]::ShowWindowAsync($qh,6);[void][HeroDualUI]::ShowWindowAsync($hh,9)
    [void][ObservedWindow]::SetWindowPos($hh,[IntPtr](-1),0,0,0,0,0x43)
    Start-Sleep -Milliseconds 800;$w=GameWindow $p
    $pt=[ObservedWindow+Point]::new();$pt.X=$w.X+$x;$pt.Y=$w.Y+$y;[uint32]$owner=0
    [void][ObservedWindow]::GetWindowThreadProcessId([ObservedWindow]::WindowFromPoint($pt),[ref]$owner)
    if($owner -ne $id -or $w.W -ne 1518 -or $w.H -ne 814){throw 'Wrong screen owner/dimensions'}
    $out="C:\HeroResults\click-$Role-$id-$([datetime]::UtcNow.ToString('HHmmss'))"
    $state|Set-Content "$out.txt";"clickedOwner=$owner x=$x y=$y"|Add-Content "$out.txt"
    Picture $p "$out.png";ClickGame $p $x $y;Start-Sleep -Milliseconds 1300
}finally{
    [void][ObservedWindow]::SetWindowPos($hh,[IntPtr](-2),0,0,0,0,0x13)
    [void][HeroDualUI]::ShowWindowAsync($qh,9)
}
