param([ValidateSet('Host','Join')][string]$Role,[ValidateSet('small','restore')][string]$Size)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Disposable guest only'}
$game=@(Get-Process Wulin|Where-Object {$_.Path -ceq "C:\HeroDual\$Role\Wulin.exe"})
if($game.Count -ne 1){throw 'Dedicated test process required'}
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class UiWindowSize {
 [StructLayout(LayoutKind.Sequential)]public struct Rect{public int left,top,right,bottom;}
 [DllImport("user32")]public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32")]public static extern bool GetClientRect(IntPtr h,out Rect r);
 [DllImport("user32")]public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
}
'@
$p=$game[0];$handle=$p.MainWindowHandle
$outer=New-Object UiWindowSize+Rect;$client=New-Object UiWindowSize+Rect
if(![UiWindowSize]::GetWindowRect($handle,[ref]$outer) -or ![UiWindowSize]::GetClientRect($handle,[ref]$client)){throw 'No measured window'}
$marker="C:\HeroResults\ui-window-$($p.Id).json"
if($Size -ceq 'small'){
 if(Test-Path $marker){throw 'Resize previously performed on this test process'}
 $old=@{PID=$p.Id;Width=$outer.right-$outer.left;Height=$outer.bottom-$outer.top;ClientWidth=$client.right;ClientHeight=$client.bottom}
 $old|ConvertTo-Json|Set-Content $marker
 $w=1024+$old.Width-$old.ClientWidth;$h=576+$old.Height-$old.ClientHeight
}else{$old=Get-Content $marker -Raw|ConvertFrom-Json;if($old.PID -ne $p.Id){throw 'Wrong original size'};$w=$old.Width;$h=$old.Height}
if(![UiWindowSize]::SetWindowPos($handle,[IntPtr]::Zero,0,0,$w,$h,0x16)){throw 'Test window rejected resize'}
Start-Sleep -Seconds 2
$outerAfter=New-Object UiWindowSize+Rect;$clientAfter=New-Object UiWindowSize+Rect
[UiWindowSize]::GetWindowRect($handle,[ref]$outerAfter)
[UiWindowSize]::GetClientRect($handle,[ref]$clientAfter)
$result=@{
 PID=$p.Id
 Phase=$Size
 Before=@{OuterWidth=$outer.right-$outer.left;OuterHeight=$outer.bottom-$outer.top;ClientWidth=$client.right;ClientHeight=$client.bottom}
 OsAfter=@{OuterWidth=$outerAfter.right-$outerAfter.left;OuterHeight=$outerAfter.bottom-$outerAfter.top;ClientWidth=$clientAfter.right;ClientHeight=$clientAfter.bottom}
 RequestedOuter=@{Width=$w;Height=$h}
}
$result|ConvertTo-Json|Set-Content "C:\HeroResults\ui-window-$($p.Id)-$Size-after.json"
if($Size -ceq 'small'){
 [IO.File]::WriteAllText("C:\HeroResults\ui-$($p.Id)-size.flag",'Resize the Unity backbuffer to 1024x576')
}
