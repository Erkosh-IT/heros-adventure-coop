param([Parameter(Mandatory)][string]$Role,[Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or $Role -cne 'Host' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Offline Host settlement only'}
. "$PSScriptRoot/UI.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class BattleEndUI{
 [StructLayout(LayoutKind.Sequential)]public struct Point{public int X,Y;}
 [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h,IntPtr order,int x,int y,int w,int height,uint flags);
 [DllImport("user32")] public static extern IntPtr WindowFromPoint(Point p);
 [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
}
"@
$hostGame=@(Get-Process Wulin|Where-Object Path -ceq 'C:\HeroDual\Host\Wulin.exe')
$peerGame=@(Get-Process Wulin|Where-Object Path -ceq 'C:\HeroDual\Join\Wulin.exe')
if($hostGame.Count -ne 1 -or $peerGame.Count -ne 1){throw 'Expected both dedicated game windows'}
$p=$hostGame[0];$hh=$p.MainWindowHandle;$jh=$peerGame[0].MainWindowHandle
$reference=Get-Content "$PSScriptRoot/battle100-settle.json" -Raw|ConvertFrom-Json
$prior="C:\HeroResults\npc99-$($reference.Stage)-Host"
$v=Get-Content "$prior/readback.json" -Raw|ConvertFrom-Json
if($p.Id -ne $v.PID -or !$v.Battle.AbandonConfirmed -or $v.Native.Control -or $v.Native.Map -ne 20310 -or $v.Battle.HostState -or (Get-FileHash "$prior/screen.png").Hash -cne $reference.Screen){throw 'Expected the confirmed friendly defeat and pinned settlement screenshot'}
try{
 [void][HeroDualUI]::ShowWindowAsync($jh,6); [void][HeroDualUI]::ShowWindowAsync($hh,9)
 [void][BattleEndUI]::SetWindowPos($hh,[IntPtr](-1),0,0,0,0,0x43);Start-Sleep -Milliseconds 700
 $pt=New-Object HeroDualUI+Pt;$rect=New-Object HeroDualUI+Rect
 if(![HeroDualUI]::ClientToScreen($hh,[ref]$pt) -or ![HeroDualUI]::GetClientRect($hh,[ref]$rect) -or $rect.r -ne 1518 -or $rect.b -ne 814){throw 'Actual game window differs from native capture'}
 $now=New-Object Drawing.Bitmap $rect.r,$rect.b;$g=[Drawing.Graphics]::FromImage($now);$src=[Drawing.Bitmap]::new("$prior/screen.png")
 try{
  $g.CopyFromScreen($pt.X,$pt.Y,0,0,$now.Size);$now.Save("C:\HeroResults\settlement-$Tag.png")
  $distance=0;$samples=0
  foreach($x in 240,380,530,690,810,940,1080,1190){foreach($y in 175,245,315,405,470,535,580){
   $i=$src.GetPixel($x,$y);$j=$now.GetPixel($x,$y);$distance+=[math]::Abs([int]$i.R-$j.R)+[math]::Abs([int]$i.G-$j.G)+[math]::Abs([int]$i.B-$j.B);$samples+=3}}
  if($distance/$samples -gt 12 -and $reference.BlockedScreen -and $reference.BlockedFile -cmatch '^settlement-\d{3}\.png$'){
   $blocked="C:\HeroResults\$($reference.BlockedFile)"
   if((Get-FileHash $blocked).Hash -cne $reference.BlockedScreen){throw 'Unexpected firewall cancel reference'}
   $dialog=[Drawing.Bitmap]::new($blocked)
   try{
    $delta=0;$checks=0
    for($x=478;$x -le 1039;$x+=7){for($y=83;$y -le 672;$y+=7){
     $i=$dialog.GetPixel($x,$y);$j=$now.GetPixel($x,$y);$delta+=[math]::Abs([int]$i.R-$j.R)+[math]::Abs([int]$i.G-$j.G)+[math]::Abs([int]$i.B-$j.B);$checks+=3}}
    if($delta/$checks -gt 2){throw 'Window does not match the captured disabled Allow and enabled Cancel prompt'}
   }finally{$dialog.Dispose()}
   $cancel=[BattleEndUI+Point]::new();$cancel.X=$pt.X+887;$cancel.Y=$pt.Y+626;[uint32]$promptPid=0
   [void][BattleEndUI]::GetWindowThreadProcessId([BattleEndUI]::WindowFromPoint($cancel),[ref]$promptPid)
   $prompt=Get-Process -Id $promptPid
   @{Pid=$prompt.Id;Name=$prompt.Name;Path=$prompt.Path;Control='Cancel';Distance=$delta/$checks}|ConvertTo-Json|Set-Content "C:\HeroResults\settlement-$Tag-firewall.json"
   if(!$prompt.Path -or !$prompt.Path.StartsWith($env:windir+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Expected a Windows-owned firewall prompt'}
   [void][HeroDualUI]::SetCursorPos($cancel.X,$cancel.Y);Start-Sleep -Milliseconds 200
   [HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero);try{Start-Sleep -Milliseconds 300}finally{[HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
   return
  }
  if($distance/$samples -gt 12){throw "Foreground capture differs from pinned defeat panel ($($distance/$samples))"}
 }finally{$src.Dispose();$g.Dispose();$now.Dispose()}
 $target=[BattleEndUI+Point]::new();$target.X=$pt.X+1050;$target.Y=$pt.Y+720;[uint32]$win=0
 [void][BattleEndUI]::GetWindowThreadProcessId([BattleEndUI]::WindowFromPoint($target),[ref]$win)
 if($win -ne $p.Id){throw 'Wrong destination under cursor'}
 [void][HeroDualUI]::SetCursorPos($target.X,$target.Y);Start-Sleep -Milliseconds 200
 [HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero);try{Start-Sleep -Milliseconds 550}finally{[HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
 Start-Sleep -Milliseconds 1600
 @{Process=$p.Id;PointOwner=$win;PixelDistance=$distance/$samples;X=1050;Y=720}|ConvertTo-Json|Set-Content "C:\HeroResults\settlement-$Tag.json"
}finally{[void][BattleEndUI]::SetWindowPos($hh,[IntPtr](-2),0,0,0,0,0x13);[void][HeroDualUI]::ShowWindowAsync($jh,9)}
