param()
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Guest required'}
Add-Type @'
using System;using System.Text;using System.Runtime.InteropServices;
public class FocusWitness {
 [DllImport("user32")]public static extern IntPtr GetForegroundWindow();
 [DllImport("user32")]public static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
 [DllImport("user32",CharSet=CharSet.Unicode)]public static extern int GetWindowText(IntPtr handle,StringBuilder title,int length);
}
'@
$w=[FocusWitness]::GetForegroundWindow();[uint32]$owner=0;$null=[FocusWitness]::GetWindowThreadProcessId($w,[ref]$owner)
$title=New-Object Text.StringBuilder 256;[void][FocusWitness]::GetWindowText($w,$title,256)
$p=Get-Process -Id $owner -ErrorAction SilentlyContinue
$games=Get-Process Wulin|Where-Object {$_.Path -in 'C:\HeroDual\Host\Wulin.exe','C:\HeroDual\Join\Wulin.exe'}|Select-Object Id,Path,SessionId,@{n='Window';e={$_.MainWindowHandle.ToInt64()}}
@{PID=$owner;Name=$p.ProcessName;Session=$p.SessionId;Window=$w.ToInt64();Title=$title.ToString();Games=@($games)}|ConvertTo-Json -Depth 3|Set-Content C:\HeroResults\ui-foreground.json
