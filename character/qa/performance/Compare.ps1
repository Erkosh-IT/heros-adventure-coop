[CmdletBinding()]
param([Parameter(Mandatory)][string]$BaselineHost,[Parameter(Mandatory)][string]$BaselineJoin,
      [Parameter(Mandatory)][string]$CandidateHost,[Parameter(Mandatory)][string]$CandidateJoin)
$ErrorActionPreference='Stop'
$pattern='FRAME CONTROL role=(Host|Join) plugin=(\d+\.\d+\.\d+\.\d+) map=1400 peer=True frames=120 firstFrame=(\d+) lastFrame=(\d+) local=(\(-?\d+, -?\d+, -?\d+\)) remote=(\(-?\d+, -?\d+, -?\d+\)) focused=(True|False) size=(\d+x\d+) meanFrameMs=([0-9.]+) maxFrameMs=([0-9.]+) utc=([0-9T:.Z-]+)'
function Windows($path,$role,$version,$release){
    $lines=@(Get-Content -LiteralPath $path)
    $label="Loading [Hero's Adventure Co-op Diagnostics $release]"
    if(!@($lines|Where-Object {$_.Contains($label)}).Count){throw "Missing chainloader release $release for $role"}
    $since=[DateTimeOffset]::MinValue
    if($release -eq '0.7.0'){
        $pin='82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'
        $receipts=@(foreach($f in Get-ChildItem -LiteralPath (Split-Path (Resolve-Path -LiteralPath $path).Path) -File -Filter 'frame-control-Baseline-*.json'){
            $r=Get-Content -LiteralPath $f.FullName -Raw|ConvertFrom-Json
            if($r.Mode -eq 'Baseline' -and $r.Target -ceq $pin -and $r.SamplerInstalled -eq $true -and
                @($r.Roles|Where-Object {$_.Role -ceq $role -and $_.Main -eq "C:\HeroDual\$role\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll"}).Count -eq 1){[DateTimeOffset]::Parse($r.Utc)}
        })
        if(!$receipts.Count){throw "Missing pinned baseline guest swap receipt for $role"}
        $since=$receipts|Sort-Object|Select-Object -First 1
    }
    foreach($line in $lines){
        if($line -notmatch $pattern -or $Matches[1] -ne $role -or $Matches[2] -ne $version){continue}
        if([DateTimeOffset]::Parse($Matches[11]) -lt $since){continue}
        if([int]$Matches[4]-[int]$Matches[3] -ne 119){throw 'Window length mismatch'}
        [pscustomobject]@{Key="$($Matches[5])|$($Matches[6])|$($Matches[7])|$($Matches[8])";First=[int]$Matches[3];Last=[int]$Matches[4];
            Mean=[double]::Parse($Matches[9],[cultureinfo]::InvariantCulture);Maximum=[double]::Parse($Matches[10],[cultureinfo]::InvariantCulture);
            Utc=$Matches[11]}
    }
}
function LongestSequence($inputWindows){
    $best=@();$current=@()
    foreach($row in @($inputWindows|Sort-Object First)){
        if($current.Count -and $current[-1].Last+1 -ne $row.First){$current=@()}
        $current+=$row
        if($current.Count -gt $best.Count){$best=$current}
    }
    $best
}
function Statistics($windows){
    $means=@($windows|Select-Object -ExpandProperty Mean|Sort-Object)
    $n=$means.Count
    $median=0.5*($means[[int][math]::Floor(($n-1)/2)]+$means[[int][math]::Floor($n/2)])
    [pscustomobject]@{Frames=120*$n;Windows=$n;FirstFrame=$windows[0].First;LastFrame=$windows[-1].Last;LastUtc=$windows[-1].Utc;
        MeanFrameMs=[math]::Round(($means|Measure-Object -Average).Average,3);
        MedianWindowMeanMs=[math]::Round($median,3);MinWindowMeanMs=$means[0];MaxWindowMeanMs=$means[-1];
        MinimumWindowMaxMs=($windows|Measure-Object Maximum -Minimum).Minimum;MaximumFrameMs=($windows|Measure-Object Maximum -Maximum).Maximum}
}
$matched=foreach($role in 'Host','Join'){
    $b=if($role -eq 'Host'){$BaselineHost}else{$BaselineJoin}
    $c=if($role -eq 'Host'){$CandidateHost}else{$CandidateJoin}
    # This archived release labels the BepInEx plugin 0.7.0 while its CLR assembly
    # version is 0.0.0.0. Require the independently pinned guest installation.
    $old=@(Windows $b $role '0.0.0.0' '0.7.0')
    $new=@(Windows $c $role '0.8.0.0' '0.8.0')
    $found=$false
    foreach($key in @($old|Select-Object -ExpandProperty Key -Unique)){
        $a=@(LongestSequence @($old | Where-Object Key -ceq $key))
        $z=@(LongestSequence @($new | Where-Object Key -ceq $key))
        $n=[math]::Min($a.Count,$z.Count)
        if($n -lt 2){continue}
        $a=Statistics @($a|Select-Object -First $n)
        $z=Statistics @($z|Select-Object -First $n)
        $grid1,$grid2,$focus,$size=$key.Split('|')
        [pscustomobject]@{Role=$role;LocalGrid=$grid1;RemoteGrid=$grid2;Focus=[bool]::Parse($focus);Resolution=$size;
            Baseline=$a;Candidate=$z;CandidateMinusBaselineMeanMs=[math]::Round($z.MeanFrameMs-$a.MeanFrameMs,3);
            CandidateMinusBaselineMedianWindowMeanMs=[math]::Round($z.MedianWindowMeanMs-$a.MedianWindowMeanMs,3)}
        $found=$true
    }
    if(!$found){throw "UNVERIFIED: $role lacks two consecutive matched windows in each build in the same grid, focus and resolution."}
}
$matched
