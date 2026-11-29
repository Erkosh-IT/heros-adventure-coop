[CmdletBinding()]
param([switch]$SelfTestOnly)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Offline dual Sandbox only'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Non-loopback networking active'}
Add-Type -AssemblyName System.Drawing
if(!('ForgePixels' -as [type])){Add-Type -Path "$PSScriptRoot/ForgePixels.cs" -ReferencedAssemblies 'System.Drawing.dll','System.Core.dll'}
$results='C:\HeroResults'
function SelfTest {
    $dir=[IO.Directory]::CreateDirectory((Join-Path $env:TEMP ('ForgePixels-'+[Guid]::NewGuid().ToString('N')))).FullName
    $frames=foreach($i in 0..2){
        $f=[ForgeFrame]::new();$f.File="$dir/$i.png";$f.Width=$f.Height=100;$f.AnchorX=$f.AnchorY=50
        $f.MinX=$f.MinY=40;$f.MaxX=$f.MaxY=60;$f.PlayerX=$f.PlayerY=0
        $bmp=[Drawing.Bitmap]::new(100,100)
        $canvas=[Drawing.Graphics]::FromImage($bmp)
        try{
            $canvas.Clear([Drawing.Color]::Navy)
            if($i -eq 1){$canvas.FillRectangle([Drawing.Brushes]::Orange,44,44,12,12)}
            $bmp.Save($f.File,[Drawing.Imaging.ImageFormat]::Png)
        }finally{$canvas.Dispose();$bmp.Dispose()}
        $f
    }
    if(![ForgePixels]::Compare($frames[0],$frames[1],$frames[2]).Pass -or
        [ForgePixels]::Compare($frames[0],$frames[0],$frames[2]).Pass){throw 'Door pixel verifier failed its positive or unchanged-image control'}
    'PASS'|Set-Content "$results/forge-pixel-selftest.txt"
}
SelfTest
if($SelfTestOnly){return}
function Extract([string]$Line,[string]$Name){
    if($Line -match ('(?:^| )'+$Name+'=([^ ]+)')){return $matches[1]}
}
function ScreenPoint([string]$Line,[string]$Name){
    $m=[regex]::Match($Line,('(?:^| )'+$Name+'=\(([-.0-9]+),\s*([-.0-9]+)(?:,\s*[-.0-9]+)?\)'))
    if($m.Success){
        $ci=[Globalization.CultureInfo]::InvariantCulture
        @([double]::Parse($m.Groups[1].Value,$ci),[double]::Parse($m.Groups[2].Value,$ci))
    }
}
function ReadFrames([string]$Role){
    $seen=@{}
    $shots=@{}
    foreach($dir in Get-ChildItem -LiteralPath $results -Directory -Filter "character-$Role-*"){
        foreach($file in Get-ChildItem -LiteralPath $dir.FullName -File -Filter 'forge-*.png'){
            if($file.Name -match '^forge-\d+-\d+-\d+\.png$'){$shots[$file.Name]=$file.FullName}
        }
    }
    foreach($log in Get-ChildItem -LiteralPath $results -File -Filter "*-$Role-LogOutput.log"){
        foreach($record in Select-String -LiteralPath $log.FullName -SimpleMatch 'FORGE QA STATE '){
            $line=$record.Line;$shot=Extract $line 'shot'
            if(!$shot -or !$shots.ContainsKey($shot) -or $seen.ContainsKey($shot)){continue}
            $process=Extract $line 'pid';$frame=Extract $line 'frame'
            if($shot -notmatch "^forge-$process-\d+-$frame\.png$" -or (Extract $line 'map') -ne '1100' -or
                (Extract $line 'building') -ne '116' -or (Extract $line 'door') -ne '117'){continue}
            $open=Extract $line 'open'
            if($open -notin 'True','False'){continue}
            $opposite=if($open -eq 'True'){'False'}else{'True'}
            if((Extract $line 'viewOpen') -ne $open -or (Extract $line 'savedOpen') -ne $open -or
                (Extract $line 'viewClosed') -ne $opposite -or (Extract $line 'blocked') -ne $opposite){continue}
            $resolution=ScreenPoint $line 'resolution';$anchor=ScreenPoint $line 'passageScreen'
            $actor=ScreenPoint $line 'playerScreen';$lo=ScreenPoint $line 'artMinScreen';$hi=ScreenPoint $line 'artMaxScreen'
            $grid=[regex]::Match($line,' playerGrid=(\([^)]*\))')
            if(!$grid.Success -or !$resolution -or !$anchor -or !$actor){continue}
            $f=[ForgeFrame]::new();$f.File=$shots[$shot];$f.Width=$resolution[0];$f.Height=$resolution[1]
            $f.AnchorX=[Math]::Round($anchor[0]);$f.AnchorY=$f.Height-1-[Math]::Round($anchor[1])
            $f.PlayerX=[Math]::Round($actor[0]);$f.PlayerY=$f.Height-1-[Math]::Round($actor[1])
            if($lo -and $hi){
                $f.MinX=[Math]::Floor([Math]::Min($lo[0],$hi[0]));$f.MaxX=[Math]::Ceiling([Math]::Max($lo[0],$hi[0]))
                $f.MinY=$f.Height-1-[Math]::Ceiling([Math]::Max($lo[1],$hi[1]))
                $f.MaxY=$f.Height-1-[Math]::Floor([Math]::Min($lo[1],$hi[1]))
            }
            $seen[$shot]=$true
            [pscustomobject]@{PID=[int]$process;Frame=[int]$frame;Open=($open -eq 'True');Grid=$grid.Groups[1].Value;
                Object=(Extract $line 'object');Camera=(Extract $line 'camera');Shot=$shot;Sample=$f;Log=$log.Name;Line=$record.LineNumber}
        }
    }
}
function VerifyRole([string]$Role){
    $samples=@(ReadFrames $Role|Sort-Object Frame)
    $last=$null;$count=0
    foreach($b in $samples.Where({!$_.Open})){
        $open=@($samples.Where({$_.Open -and $_.PID -eq $b.PID -and $_.Object -eq $b.Object -and
            $_.Camera -eq $b.Camera -and $_.Grid -eq $b.Grid}))
        foreach($a in $open.Where({$_.Frame -lt $b.Frame})){
            foreach($c in $open.Where({$_.Frame -gt $b.Frame})){
                $count++;$m=[ForgePixels]::Compare($a.Sample,$b.Sample,$c.Sample)
                $last=[ordered]@{Role=$Role;Status='UNVERIFIED';PID=$b.PID;Original=$a.Shot;Closed=$b.Shot;Reopened=$c.Shot;
                    Grid=$b.Grid;Camera=$b.Camera;Samples=$samples.Count;Triples=$count;Measurement=$m;
                    NativeEvidence=@("$($a.Log):$($a.Line)","$($b.Log):$($b.Line)","$($c.Log):$($c.Line)")}
                if($m.Pass){$last.Status='PASS';return [pscustomobject]$last}
            }
        }
    }
    if($last){return [pscustomobject]$last}
    [pscustomobject]@{Role=$Role;Status='UNVERIFIED';Samples=$samples.Count;Triples=0;
        Reason='Missing native-consistent open/closed/reopened screenshots from one camera, process, object and stationary player cell'}
}
$roles=@(VerifyRole 'Host';VerifyRole 'Join')
$verified=@($roles.Where({$_.Status -eq 'PASS'})).Count -eq 2 -and $roles[0].PID -ne $roles[1].PID
$status=if($verified){'PASS'}else{'UNVERIFIED'}
[ordered]@{Status=$status;VerifiedUtc=[DateTime]::UtcNow.ToString('o');Roles=$roles}|
    ConvertTo-Json -Depth 6|Set-Content "$results/forge-pixels.json" -Encoding UTF8
$status
