param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,[Parameter(Mandatory)][int]$X,[Parameter(Mandatory)][int]$Y)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Guest only'}
. "$PSScriptRoot\UI.ps1"
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CharacterClick{
 [StructLayout(LayoutKind.Sequential)] public struct Pt{public int x,y;}
 [DllImport("user32")] public static extern bool GetCursorPos(out Pt pt);
 [DllImport("user32")] public static extern IntPtr WindowFromPoint(Pt pt);
 [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
}
'@
$p=@(Get-Process Wulin|Where-Object Path -eq "C:\HeroDual\$Role\Wulin.exe")
if($p.Count -ne 1){throw 'Role unavailable'}
$w=GameWindow $p[0]
if($X -lt 0 -or $Y -lt 0 -or $X -ge $w.W -or $Y -ge $w.H){throw 'Outside game'}
$null=[HeroDualUI]::SetCursorPos($w.X+$X,$w.Y+$Y)
Start-Sleep -Milliseconds 350
if([HeroDualUI]::GetForegroundWindow() -ne $p[0].MainWindowHandle){throw 'Focus lost'}
$pt=New-Object CharacterClick+Pt;$null=[CharacterClick]::GetCursorPos([ref]$pt)
[uint32]$owner=0;$under=[CharacterClick]::WindowFromPoint($pt);$null=[CharacterClick]::GetWindowThreadProcessId($under,[ref]$owner)
"$(Get-Date -Format o) requested=$X,$Y actual=$($pt.x),$($pt.y) origin=$($w.X),$($w.Y) owner=$owner intended=$($p[0].Id)"|Add-Content 'C:\HeroResults\long-clicks.txt'
if($owner -ne $p[0].Id){throw 'Another window is covering the target'}
[HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
try{Start-Sleep -Milliseconds 800}finally{[HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
Start-Sleep -Seconds 2
"$(Get-Date -Format o) clicked $Role $X,$Y window=$($w.W)x$($w.H) origin=$($w.X),$($w.Y)"|Add-Content 'C:\HeroResults\long-clicks.txt'
