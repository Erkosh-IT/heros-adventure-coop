$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Sandbox only'}
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class GuestSecurityWindow {
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
}
'@
foreach($title in 'Windows Security','Безопасность Windows'){
    $window=[GuestSecurityWindow]::FindWindow('Shell_SystemDialogProxy',$title)
    if($window -eq [IntPtr]::Zero){continue}
    [uint32]$ownerId=0
    $null=[GuestSecurityWindow]::GetWindowThreadProcessId($window,[ref]$ownerId)
    if((Get-Process -Id $ownerId).ProcessName -cne 'PickerHost'){throw 'Unexpected dialog owner'}
    # Close this disposable guest notification without granting network access.
    $closed=[GuestSecurityWindow]::PostMessage($window,16,[IntPtr]::Zero,[IntPtr]::Zero)
    "$([datetime]::UtcNow.ToString('o')) Requested normal window close: $closed hwnd=$window picker=$ownerId"|Add-Content 'C:\HeroResults\decline-prompt.txt'
}
