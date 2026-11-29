$ErrorActionPreference = 'Stop'
$mod = (Resolve-Path "$PSScriptRoot/..").Path
$archive = "$mod/build/smoke-d45550808a7f4405a2847b235e24a8f1/results"
$out = Join-Path $mod ("build/simulator-frame-fixture-" + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $out
$first = "$archive/visual-roaming.png"
$capture = [regex]::Match((Get-Content "$archive/LogOutput.log" -Raw),'VISUAL ROAMING[^\r\n]* x=(\d+) y=(\d+)')
if (!$capture.Success) { throw 'Missing archived pixel coordinates.' }
Add-Type -AssemblyName System.Drawing
$frame = [Drawing.Bitmap]::new($first)
$moved = [Drawing.Bitmap]::new($frame)
$scroll = [Drawing.Bitmap]::new($frame.Width,$frame.Height)
try {
    $x = [int]$capture.Groups[1].Value
    $y = $frame.Height-1-[int]$capture.Groups[2].Value
    foreach ($dx in -21..21) {
        foreach ($dy in -23..23) {
            $color = $frame.GetPixel($x+$dx,$y+$dy)
            if ($color.R -lt 90 -and $color.G -gt 180 -and $color.B -gt 180) {
                $moved.SetPixel($x+$dx,$y+$dy,$frame.GetPixel($x+$dx+41,$y+$dy))
                $moved.SetPixel($x+$dx+60,$y+$dy,$color)
            }
        }
    }
    $moved.Save("$out/moved.png",[Drawing.Imaging.ImageFormat]::Png)
    $g = [Drawing.Graphics]::FromImage($scroll)
    try { $g.DrawImageUnscaled($frame,28,0) } finally { $g.Dispose() }
    $scroll.Save("$out/scroll.png",[Drawing.Imaging.ImageFormat]::Png)
} finally { $frame.Dispose(); $moved.Dispose(); $scroll.Dispose() }
$lines = @('NETWORK REMOTE map=5006 localGrid=(1, 2, 0) remoteGrid=(4, 5, 0) remoteWorld=(10, 0, 0)',
           'NETWORK REMOTE map=5006 localGrid=(1, 2, 0) remoteGrid=(5, 5, 0) remoteWorld=(11, 0, 0)')
$lines | Set-Content -LiteralPath "$out/fixture.log"
$opts = @{ FirstPng=$first; SecondPng="$out/moved.png"; Map=5006; FirstGrid='4,5,0'; SecondGrid='5,5,0'; GameLog="$out/fixture.log" }
$checker = "$mod/loopback/Measure-RemoteDiamond.ps1"
$null = & $checker @opts
foreach ($case in 'unchanged','camera pan','moving host') {
    if ($case -eq 'unchanged') { $opts.SecondPng=$first; $reason='same screen position' }
    if ($case -eq 'camera pan') { $opts.SecondPng="$out/scroll.png"; $reason='matching scenery' }
    if ($case -eq 'moving host') {
        $opts.SecondPng="$out/moved.png"; $reason='stationary native grid'
        $lines[1] = $lines[1].Replace('localGrid=(1, 2, 0)','localGrid=(2, 2, 0)')
        $lines | Set-Content -LiteralPath "$out/fixture.log"
    }
    try { $null = & $checker @opts } catch { if ($_.Exception.Message -match $reason) { continue }; throw }
    throw "Unexpected acceptance: $case"
}
'PASS image fixtures: moving diamond on fixed scenery accepted; duplicate, camera pan and moving native grid rejected.'
