[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FirstPng,
    [Parameter(Mandatory)][string]$SecondPng,
    [Parameter(Mandatory)][int]$Map,
    [Parameter(Mandatory)][ValidatePattern('^-?\d+,-?\d+,-?\d+$')][string]$FirstGrid,
    [Parameter(Mandatory)][ValidatePattern('^-?\d+,-?\d+,-?\d+$')][string]$SecondGrid,
    [string]$GameLog = 'C:\HeroCoop070\game\BepInEx\LogOutput.log'
)
$ErrorActionPreference = 'Stop'
if ($Map -le 0 -or $FirstGrid -eq $SecondGrid) { throw 'Supply one roaming map and two different remote cells.' }
$previous = $null
$hostGrid = $null
foreach ($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $GameLog).Path)) {
    if ($line -match 'NETWORK READY|VISUAL DISABLED') { $previous = $null; $hostGrid = $null; continue }
    if ($line -match 'VISUAL CLEANED') { $previous = $null; continue }
    if ($line -notmatch 'NETWORK REMOTE map=(\d+) localGrid=\(([^)]+)\) remoteGrid=\(([^)]+)\) remoteWorld=\(([^)]+)\)') { continue }
    $local = $Matches[2].Replace(' ','')
    $remote = $Matches[3].Replace(' ','')
    $world = $Matches[4]
    if ([int]$Matches[1] -eq $Map -and $previous -and $remote -eq $SecondGrid -and $previous.Local -eq $local -and $previous.World -ne $world) {
        $hostGrid = $local
    }
    $previous = if ([int]$Matches[1] -eq $Map -and $remote -eq $FirstGrid) { @{Local=$local;World=$world} } else { $null }
}
if (!$hostGrid) { throw 'No adjacent A-to-B remote updates with a stationary native grid and changed remote world position on the specified map.' }
Add-Type -AssemblyName System.Drawing
if (!('HeroDiamondPixels' -as [type])) {
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Collections.Generic;
public static class HeroDiamondPixels {
    static int Difference(Color a,Color b) {
        return Math.Max(Math.Abs(a.R-b.R),Math.Max(Math.Abs(a.G-b.G),Math.Abs(a.B-b.B)));
    }
    public static void CheckScene(Bitmap first,Bitmap second,Point a,Point b) {
        int samples=0, stable=0;
        for(int y=first.Height/5; y<first.Height*4/5; y+=7) {
            for(int x=first.Width/5; x<first.Width*4/5; x+=7) {
                if ((Math.Abs(x-a.X)<23 && Math.Abs(y-a.Y)<26) || (Math.Abs(x-b.X)<23 && Math.Abs(y-b.Y)<26)) continue;
                var oldPixel=first.GetPixel(x,y);
                if(Math.Max(Difference(oldPixel, first.GetPixel(x+3,y)),Difference(oldPixel,first.GetPixel(x,y+3)))<20) continue;
                samples++;
                if(Difference(oldPixel,second.GetPixel(x,y))<=20) stable++;
            }
        }
        if(samples<40 || stable<samples*0.75) throw new Exception("Insufficient matching scenery. Keep the native player, camera and capture bounds fixed.");
    }
    public static Point Center(Bitmap image) {
        int w=image.Width, h=image.Height;
        if (w < 80 || h < 80 || (long)w*h > 12000000) throw new Exception("Unexpected screenshot dimensions.");
        var cyan=new bool[w,h];
        int lit=0;
        for (int y=0; y<h; y++) for (int x=0; x<w; x++) {
            var c=image.GetPixel(x,y);
            cyan[x,y]=c.R < 90 && c.G > 180 && c.B > 180;
            if (Math.Max(c.R, Math.Max(c.G,c.B)) > 40) lit++;
        }
        if (lit < w*h/10) throw new Exception("Too little visible scenery; take the frame during roaming.");
        var candidates=new List<Point>();
        for (int y=19; y<h-19; y++) for (int x=17; x<w-17; x++) {
            if (cyan[x,y] || !cyan[x-15,y] || !cyan[x+15,y] || !cyan[x,y-17] || !cyan[x,y+17]) continue;
            bool ok=true;
            foreach (int dx in new[]{-1,1}) foreach (int dy in new[]{-1,1}) {
                int hits=0;
                for(int i=3;i<=12;i++) {
                    int edge=(int)Math.Round(18*(1-i/15.0));
                    if(cyan[x+i*dx,y+dy*edge]) hits++;
                }
                if(hits<8) ok=false;
            }
            if(ok) candidates.Add(new Point(x,y));
        }
        if(candidates.Count==0) throw new Exception("No full-size four-edge cyan diamond found.");
        int sumX=0,sumY=0;
        foreach(var p in candidates) {
            if(Math.Abs(p.X-candidates[0].X)>6 || Math.Abs(p.Y-candidates[0].Y)>6)
                throw new Exception("Ambiguous image: several cyan diamonds.");
            sumX+=p.X; sumY+=p.Y;
        }
        return new Point(sumX/candidates.Count,sumY/candidates.Count);
    }
}
'@
}
$images = @()
try {
    foreach ($path in $FirstPng,$SecondPng) { $images += [Drawing.Bitmap]::new((Resolve-Path -LiteralPath $path).Path) }
    if ($images[0].Size -ne $images[1].Size) { throw 'Use matching, unscaled game captures.' }
    $a = [HeroDiamondPixels]::Center($images[0])
    $b = [HeroDiamondPixels]::Center($images[1])
    if ([Math]::Max([Math]::Abs($a.X-$b.X),[Math]::Abs($a.Y-$b.Y)) -lt 8) { throw 'Diamond stayed at the same screen position.' }
    [HeroDiamondPixels]::CheckScene($images[0],$images[1],$a,$b)
    "PASS supplied frames show a cyan diamond moving from $a to $b. Log shows map $Map, native grid $hostGrid and remote $FirstGrid -> $SecondGrid."
} finally { foreach ($image in $images) { $image.Dispose() } }
