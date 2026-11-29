param([Parameter(Mandatory)][ValidateSet('Host','Join','Both')][string]$Role)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Disposable guest only'}
if($Role -eq 'Both'){
    $deadline=[datetime]::UtcNow.AddMinutes(4)
    do{
        $ready=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object {$_.Path -in 'C:\HeroDual\Host\Wulin.exe','C:\HeroDual\Join\Wulin.exe' -and $_.MainWindowHandle})
        if($ready.Count -eq 2){break}
        Start-Sleep -Seconds 1
    }while([datetime]::UtcNow -lt $deadline)
    if($ready.Count -ne 2){throw 'Both real game windows were not ready'}
    foreach($r in 'Host','Join'){
        $child=Start-Process -FilePath "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\HeroSmoke\Load-OnlyWindow.ps1 -Role $r" -Wait -PassThru -WindowStyle Hidden
        if($child.ExitCode -ne 0){throw "Could not open $r checkpoint"}
    }
    return
}
$other=if($Role -eq 'Host'){'Join'}else{'Host'}
$a=@(Get-Process Wulin|Where-Object Path -ceq "C:\HeroDual\$Role\Wulin.exe")
$b=@(Get-Process Wulin|Where-Object Path -ceq "C:\HeroDual\$other\Wulin.exe")
if($a.Count -ne 1 -or $b.Count -ne 1 -or !$a[0].MainWindowHandle -or !$b[0].MainWindowHandle){throw 'Both real game windows required'}
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ShrineWindowOrder {
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr window,int state);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window,IntPtr order,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
}
'@
$ah=$a[0].MainWindowHandle;$bh=$b[0].MainWindowHandle
try{
    [void][ShrineWindowOrder]::ShowWindowAsync($bh,6)
    Start-Sleep -Milliseconds 700
    if(![ShrineWindowOrder]::IsIconic($bh)){throw 'Other game window did not minimize'}
    [void][ShrineWindowOrder]::ShowWindowAsync($ah,9)
    [void][ShrineWindowOrder]::SetWindowPos($ah,[IntPtr](-1),0,0,0,0,0x43)
    Start-Sleep -Milliseconds 1200
    & "$PSScriptRoot/Load-ShrineGuest.ps1" -Role $Role
}finally{
    [void][ShrineWindowOrder]::SetWindowPos($ah,[IntPtr](-2),0,0,0,0,0x13)
    [void][ShrineWindowOrder]::ShowWindowAsync($bh,9)
}
