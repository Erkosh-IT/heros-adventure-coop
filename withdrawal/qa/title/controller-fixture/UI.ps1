Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class HeroDualUI {
 [StructLayout(LayoutKind.Sequential)] public struct Pt{public int x,y;}
 [StructLayout(LayoutKind.Sequential)] public struct Rect{public int l,t,r,b;}
 [DllImport("user32")] public static extern IntPtr WindowFromPoint(Pt point);
 [DllImport("user32")] public static extern bool SetProcessDPIAware();
 [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr w);
 [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32")] public static extern bool GetClientRect(IntPtr w,out Rect r);
 [DllImport("user32")] public static extern bool ClientToScreen(IntPtr w,ref Pt p);
 [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32")] public static extern void mouse_event(uint f,uint x,uint y,uint data,UIntPtr extra);
 [DllImport("user32")] public static extern void keybd_event(byte k,byte scan,uint f,UIntPtr extra);
 [DllImport("user32")] public static extern uint MapVirtualKey(uint key,uint type);
 [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr h,int cmd);
}
'@
$null=[HeroDualUI]::SetProcessDPIAware()
function GameWindow($p){
    $p.Refresh();$h=$p.MainWindowHandle
    if(!$h.ToInt64()){throw 'Window unavailable'}
    if([HeroDualUI]::GetForegroundWindow() -ne $h){
        $null=[HeroDualUI]::ShowWindowAsync($h,9)
        $shell=New-Object -ComObject WScript.Shell
        $shell.SendKeys('%');$null=$shell.AppActivate($p.Id);$null=[HeroDualUI]::SetForegroundWindow($h);Start-Sleep -Milliseconds 400
    }
    if([HeroDualUI]::GetForegroundWindow() -ne $h -and
        $env:USERNAME -ceq 'WDAGUtilityAccount' -and $PSScriptRoot -ceq 'C:\HeroSmoke' -and
        $p.Path -in 'C:\HeroDual\Host\Wulin.exe','C:\HeroDual\Join\Wulin.exe'){
        # Activate the indicated window as a user would by clicking its empty title-bar area.
        $at=New-Object HeroDualUI+Pt
        $at.x=190
        $at.y=-10
        if([HeroDualUI]::ClientToScreen($h,[ref]$at) -and [HeroDualUI]::WindowFromPoint($at) -eq $h){
            [void][HeroDualUI]::SetCursorPos($at.x,$at.y)
            [HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
            Start-Sleep -Milliseconds 90
            [HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
            Start-Sleep -Milliseconds 300
        }
    }
    if([HeroDualUI]::GetForegroundWindow() -ne $h){throw 'Wrong foreground window'}
    $pt=New-Object HeroDualUI+Pt;$rect=New-Object HeroDualUI+Rect
    if(![HeroDualUI]::ClientToScreen($h,[ref]$pt) -or ![HeroDualUI]::GetClientRect($h,[ref]$rect)){throw 'Invalid rectangle'}
    if($rect.r -lt 300 -or $rect.r -gt 4096 -or $rect.b -lt 200 -or $rect.b -gt 2160){throw 'Invalid dimensions'}
    [pscustomobject]@{X=$pt.x;Y=$pt.y;W=$rect.r;H=$rect.b}
}
function Picture($p,$path){
    $w=GameWindow $p;$im=[Drawing.Bitmap]::new($w.W,$w.H);$g=[Drawing.Graphics]::FromImage($im)
    try{$g.CopyFromScreen($w.X,$w.Y,0,0,$im.Size);$im.Save($path,[Drawing.Imaging.ImageFormat]::Png)}finally{$g.Dispose();$im.Dispose()}
}
function ClickGame($p,[int]$x,[int]$y){
    $w=GameWindow $p
    if($x -lt 0 -or $y -lt 0 -or $x -ge $w.W -or $y -ge $w.H){throw 'Click outside client'}
    $null=[HeroDualUI]::SetCursorPos($w.X+$x,$w.Y+$y);Start-Sleep -Milliseconds 150
    [HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 130
    [HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 250
}
function KeyGame($p,[byte]$k,[int]$duration){
    $null=GameWindow $p;$scan=[byte][HeroDualUI]::MapVirtualKey($k,0)
    [HeroDualUI]::keybd_event($k,$scan,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds ([math]::Min(2000,[math]::Max(80,$duration)))
    [HeroDualUI]::keybd_event($k,$scan,2,[UIntPtr]::Zero);Start-Sleep -Milliseconds 200
}
