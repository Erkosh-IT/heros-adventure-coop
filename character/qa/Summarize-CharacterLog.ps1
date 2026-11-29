param([Parameter(Mandatory)][string]$GameLog)
$ErrorActionPreference='Stop'
$active=$null;$expected=$null;$previous=$null
$created=0;$cleaned=0;$errors=[Collections.Generic.List[string]]::new()
$poses=[Collections.Generic.List[object]]::new();$lifetimes=[Collections.Generic.List[object]]::new()
$timing=@{True=@();False=@()}
$culture=[Globalization.CultureInfo]::InvariantCulture
function Get-Median($values){$sorted=@($values|Sort-Object);if(!$sorted.Count){return $null};$m=[int][Math]::Floor($sorted.Count/2);if($sorted.Count%2){$sorted[$m]}else{($sorted[$m-1]+$sorted[$m])/2}}
foreach($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $GameLog).Path)){
    if($line -match 'CHARACTER DISABLED|VISUAL FAILED|VISUAL DISABLED'){$errors.Add($line);continue}
    if($line -match 'CHARACTER CREATED gen=(\d+) map=(\d+) object=(-?\d+)'){
        if($active){$errors.Add("Creation before cleanup of $($active.Id)")}
        $created++;$active=[pscustomobject]@{Generation=[int]$Matches[1];Map=[int]$Matches[2];Id=[int]$Matches[3];Cleaned=$false}
        $lifetimes.Add($active)
        continue
    }
    if($line -match 'CHARACTER CLEANED gen=(\d+) map=(\d+) object=(-?\d+)'){
        $cleaned++
        if(!$active -or $active.Generation -ne [int]$Matches[1] -or $active.Map -ne [int]$Matches[2] -or $active.Id -ne [int]$Matches[3]){$errors.Add("Unmatched cleanup: $line")}
        else{$active.Cleaned=$true}
        $active=$null;$previous=$null;$expected=$null
        continue
    }
    if($line -match 'NETWORK REMOTE map=(\d+) localGrid=\([^)]+\) remoteGrid=(\([^)]+\)) remoteWorld=\(([^,]+),\s*([^,]+),'){
        $grid=$Matches[2];$x=[double]::Parse($Matches[3],$culture);$y=[double]::Parse($Matches[4],$culture);$map=[int]$Matches[1]
        if($previous -and $previous.Map -eq $map){
            $dx=$x-$previous.X;$dy=$y-$previous.Y
            if($dx -ge 0 -and $dy -gt 0){$expected='up'}elseif($dx -ge 0 -and $dy -lt 0){$expected='right'}
            elseif($dx -lt 0){$expected=if($dy -lt 0){'down'}else{'left'}}
        }
        $previous=@{Map=$map;Grid=$grid;X=$x;Y=$y}
        continue
    }
    if($line -match 'CHARACTER POSE gen=(\d+) map=(\d+) pose=(walk|idle) face=(\w+) flipX=(True|False) clip=(\S+) grid=(\([^)]+\)) localGrid=(\([^)]+\))'){
        $pose=$Matches[3];$face=$Matches[4].ToLowerInvariant();$clip=$Matches[6];$flip=[bool]::Parse($Matches[5])
        $dir=if($pose -eq 'walk' -and $previous -and $previous.Grid -eq $Matches[7]){$expected}else{$null}
        $poses.Add([pscustomobject]@{Generation=[int]$Matches[1];Map=[int]$Matches[2];Pose=$pose;Face=$face;Flip=$flip;Clip=$clip;RemoteGrid=$Matches[7];LocalGrid=$Matches[8];ExpectedFromWorldDelta=$dir})
        if($dir -and $dir -ne $face){$errors.Add("Facing mismatch: $line expected=$dir")}
        if(($face -in 'up','down') -ne $flip){$errors.Add("Flip mismatch: $line")}
        if($clip[0] -notin 'Z','B' -or ($clip[0] -eq 'B') -ne ($face -in 'up','left')){$errors.Add("Front/back mismatch: $line")}
        continue
    }
    if($line -match 'CHARACTER TIMING peer=(True|False) frames=(\d+) meanFrameMs=([\d.]+) maxFrameMs=([\d.]+) meanPresentationMs=([\d.]+)'){
        $timing[$Matches[1]]+=@([pscustomobject]@{Frames=[int]$Matches[2];MeanFrameMs=[double]::Parse($Matches[3],$culture);MaximumFrameMs=[double]::Parse($Matches[4],$culture);MeanPresentationMs=[double]::Parse($Matches[5],$culture)})
    }
}
$stats=foreach($k in 'True','False'){
    $v=@($timing[$k])
    [pscustomobject]@{Peer=$k;Windows=$v.Count;MedianOfMeanFrameMs=(Get-Median @($v|ForEach-Object MeanFrameMs));MedianOfMeanPresentationMs=(Get-Median @($v|ForEach-Object MeanPresentationMs));Samples=$v}
}
[pscustomobject]@{Log=$GameLog;Creations=$created;Cleanups=$cleaned;ActiveAtEnd=$active;Lifetimes=$lifetimes.ToArray()
    Poses=$poses.ToArray();CheckedWalkDirections=@($poses|Where-Object ExpectedFromWorldDelta).Count;Timing=$stats;Errors=$errors.ToArray()}
