param([Parameter(Mandatory)][string]$GameLog,[Parameter(Mandatory)][string]$CaptureDirectory)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $CaptureDirectory).Path
$timestamp=$null
if((Split-Path $dir -Leaf) -match '^character-(Host|Join)-(\d+)$'){
    $attempt=$Matches[2];$role=$Matches[1]
    $log=(Get-Item -LiteralPath $GameLog)
    if($log.Name -notmatch ('^(\d+)-'+$role+'-LogOutput\.log$')){throw 'Role and log do not match capture directory'}
    $process=Join-Path $log.DirectoryName ($Matches[1]+'-'+$role+'-process-'+$attempt+'.json')
    $timestamp=[DateTimeOffset]::Parse((Get-Content -LiteralPath $process -Raw|ConvertFrom-Json).StartedUtc).UtcDateTime
}
Add-Type -AssemblyName System.Drawing
$invariant=[Globalization.CultureInfo]::InvariantCulture
function Pair($text){
    $values=$text.Trim('(',')').Split(',')
    @([double]::Parse($values[0],$invariant),[double]::Parse($values[1],$invariant))
}
function Box($low,$high,[int]$w,[int]$h) {
    $l=Pair $low;$u=Pair $high
    $x=[Math]::Max(0,[int][Math]::Floor([Math]::Min($l[0],$u[0]))-2)
    $y=[Math]::Max(0,[int][Math]::Floor($h-[Math]::Max($l[1],$u[1]))-2)
    $right=[Math]::Min($w,[int][Math]::Ceiling([Math]::Max($l[0],$u[0]))+2)
    $bottom=[Math]::Min($h,[int][Math]::Ceiling($h-[Math]::Min($l[1],$u[1]))+2)
    @($x,$y,($right-$x),($bottom-$y))
}
function Point($value,[int]$h){
    $p=Pair $value
    ([int][Math]::Round($p[0])).ToString()+','+([int][Math]::Round($h-$p[1])).ToString()
}
foreach($line in [IO.File]::ReadLines((Resolve-Path -LiteralPath $GameLog).Path)){
    $start=$line.IndexOf('CHARACTER FRAME ')
    if($start -lt 0){continue}
    $kv=@{}
    foreach($match in [regex]::Matches($line.Substring($start),'(?<key>\w+)=(?<value>\([^)]+\)|[^\s]+)')){
        $kv[$match.Groups['key'].Value]=$match.Groups['value'].Value
    }
    foreach($key in 'gen','map','pose','face','flipX','clip','sprite','spriteId','localGrid','remoteGrid','foot','localFoot','low','high','localLow','localHigh','size','capture'){
        if(!$kv.ContainsKey($key)){throw "Incomplete character frame: $key"}
    }
    if($kv.capture -notmatch '^[\w.-]+\.png$'){throw 'Unexpected capture name'}
    $path=Join-Path $dir $kv.capture
    if(!(Test-Path -LiteralPath $path)){continue}
    if($null -ne $timestamp -and (Get-Item -LiteralPath $path).LastWriteTimeUtc -lt $timestamp){continue}
    $dims=Pair $kv.size
    $image=[Drawing.Image]::FromFile($path)
    try{
        if($image.Width -ne $dims[0] -or $image.Height -ne $dims[1]){throw "Capture dimensions do not match telemetry: $path"}
        $box=(Box $kv.low $kv.high $image.Width $image.Height) -join ','
        $localBox=(Box $kv.localLow $kv.localHigh $image.Width $image.Height) -join ','
        [pscustomobject]@{Path=$path;Generation=[int]$kv.gen;Map=[int]$kv.map;Mode=$kv.pose;Face=$kv.face
            FlipX=[bool]::Parse($kv.flipX);Clip=$kv.clip;Sprite=$kv.sprite;SpriteId=$kv.spriteId;Foot=(Point $kv.foot $image.Height)
            LocalFoot=(Point $kv.localFoot $image.Height);Box=$box;LocalBox=$localBox;RemoteGrid=$kv.remoteGrid;LocalGrid=$kv.localGrid
            Target=(Point $kv.target $image.Height);Time=$(if($kv.ContainsKey('time')){[double]::Parse($kv.time,$invariant)})
            NativeKeys=$(if($kv.ContainsKey('keys')){[int]$kv.keys})}
    }finally{$image.Dispose()}
}
