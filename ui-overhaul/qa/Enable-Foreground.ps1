param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path;$r=(Resolve-Path $Run).Path;$c="$r/control"
if((Split-Path $r) -cne "$m\build" -or (Test-Path "$r/results/events.txt") -or !(Test-Path "$c/ui-pins.json")){throw 'Fresh staged UI lab required'}
$path="$c/UI.ps1";$ui=[IO.File]::ReadAllText($path)
$decl=' [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr w);'
$end='    if([HeroDualUI]::GetForegroundWindow() -ne $h){throw ''Wrong foreground window''}'
if(!$ui.Contains($decl) -or !$ui.Contains($end)){throw 'Stock pointer fixture changed'}
$extra=@'
    if([HeroDualUI]::GetForegroundWindow() -ne $h -and $env:USERNAME -ceq 'WDAGUtilityAccount' -and
       $PSScriptRoot -ceq 'C:\HeroSmoke' -and $p.Path -in 'C:\HeroDual\Host\Wulin.exe','C:\HeroDual\Join\Wulin.exe'){
        # A borderless game can entirely cover its peer. Raise only the requested test
        # window and give it a real click in the measured empty upper-left margin.
        try {
            [void][HeroDualUI]::SetWindowPos($h,[IntPtr](-1),0,0,0,0,0x43)
            Start-Sleep -Milliseconds 350
            $point=New-Object HeroDualUI+Pt;$point.x=3;$point.y=3
            if([HeroDualUI]::ClientToScreen($h,[ref]$point) -and [HeroDualUI]::WindowFromPoint($point) -eq $h){
                [void][HeroDualUI]::SetCursorPos($point.x,$point.y)
                [HeroDualUI]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
                try { Start-Sleep -Milliseconds 180 } finally { [HeroDualUI]::mouse_event(4,0,0,0,[UIntPtr]::Zero) }
                Start-Sleep -Milliseconds 350
            }
        } finally { [void][HeroDualUI]::SetWindowPos($h,[IntPtr](-2),0,0,0,0,0x13) }
    }
'@
$ui=$ui.Replace($decl,$decl+[Environment]::NewLine+' [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);')
$ui=$ui.Replace($end,$extra+[Environment]::NewLine+$end)
[IO.File]::WriteAllText($path,$ui,[Text.UTF8Encoding]::new($true))
& "$PSScriptRoot/Enable-Pointer.ps1" -Run $r
