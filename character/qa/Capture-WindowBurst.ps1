param(
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Receiver,
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9-]{1,30}$')][string]$Label,
    [switch]$WaitForSender,
    [ValidateRange(1,18)][int]$Frames = 18
)
$ErrorActionPreference = 'Stop'
if ($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount') { throw 'Guest QA controller only' }
$sender = if ($Receiver -eq 'Host') { 'Join' } else { 'Host' }
function Game([string]$role) {
    $gamePath = "C:\HeroDual\$role\Wulin.exe"
    $processes = @(Get-Process -Name Wulin | Where-Object Path -eq $gamePath)
    if ($processes.Count -ne 1 -or $processes[0].MainWindowHandle -eq [IntPtr]::Zero) { throw "Missing $role game window" }
    $processes[0]
}
$directory = "C:\HeroResults\burst-$Label-$Receiver"
if (Test-Path -LiteralPath $directory) { throw 'Capture label already used' }
$null = New-Item -ItemType Directory -Path $directory
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class HeroGameWindowPixels {
    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hwnd, out Rect area);
    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    public static Bitmap Capture(IntPtr window) {
        Rect r;
        if (!GetClientRect(window, out r) || r.Right < 320 || r.Bottom < 200 || r.Right > 4096 || r.Bottom > 2160)
            throw new InvalidOperationException("Unexpected game client dimensions");
        var image = new Bitmap(r.Right,r.Bottom);
        try {
            using (var dc = Graphics.FromImage(image)) {
                var h = dc.GetHdc();
                try {
                    if (!PrintWindow(window,h,3)) throw new InvalidOperationException("Unsuccessful game-window capture");
                } finally { dc.ReleaseHdc(h); }
            }
            return image;
        } catch { image.Dispose(); throw; }
    }
}
'@
$null = [HeroGameWindowPixels]::SetProcessDPIAware()
$target = Game $Receiver
$other = Game $sender
$targetHandle = $target.MainWindowHandle
$senderHandle = $other.MainWindowHandle
if ($WaitForSender) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    'ready' | Set-Content -LiteralPath "$directory/armed.txt"
    while ([HeroGameWindowPixels]::GetForegroundWindow() -ne $senderHandle) {
        if ($timer.Elapsed.TotalSeconds -ge 180) { throw 'Timed out waiting for sender focus' }
        Start-Sleep -Milliseconds 50
    }
}
$rows = @()
$images = @()
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    for ($i=0; $i -lt $Frames; $i++) {
        $wait = 160 * $i - $timer.ElapsedMilliseconds
        if ($wait -gt 0) { Start-Sleep -Milliseconds $wait }
        $utc = [datetime]::UtcNow.ToString('o')
        $images += [HeroGameWindowPixels]::Capture($targetHandle)
        $rows += [pscustomobject]@{Index=$i;StartedUtc=$utc;FinishedUtc=[datetime]::UtcNow.ToString('o');ElapsedMs=$timer.ElapsedMilliseconds;ReceiverPID=$target.Id;SenderPID=$other.Id;SenderFocused=([HeroGameWindowPixels]::GetForegroundWindow() -eq $senderHandle)}
        if ($timer.Elapsed.TotalSeconds -gt 6) { break }
    }
    for ($i=0; $i -lt $images.Count; $i++) {
        $images[$i].Save(("$directory/{0:D2}.png" -f $i),[Drawing.Imaging.ImageFormat]::Png)
    }
    $rows | ConvertTo-Json | Set-Content -LiteralPath "$directory/times.json"
} finally { foreach ($image in $images) { $image.Dispose() } }
