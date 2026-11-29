param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string[]]$Actions)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path $Run).Path
$build=(Resolve-Path "$PSScriptRoot/../../build").Path
$dual=Test-Path "$dir/pickup-dual-preflight.json"
if((Split-Path $dir) -ne $build -or (Split-Path $dir -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$' -or
    (!$dual -and !(Test-Path "$dir/shrine-preflight.json")) -or (Test-Path "$dir/results/done.txt")){throw 'Active isolated shrine run required'}
foreach($verb in $Actions){
    $body=$verb
    if($dual){
        if($verb -cnotmatch '^(Host|Join) (.+)$' -or $Matches[2] -ceq 'slot'){throw "Expected a role and supported dual input: $verb"}
        $body=$Matches[2]
    }
    if($body -cnotmatch '^(info|shot|slot|close|restart|end|wait [0-9]{1,5}|click [0-9]{1,4} [0-9]{1,4}|key [0-9]{1,3} [0-9]{1,4})$'){throw "Unsupported action: $verb"}
}
$prior=Get-ChildItem "$dir/commands" -File|Where-Object Name -match '^\d{3}\.txt$'|Sort-Object Name|Select-Object -Last 1
$n=if($prior){[int]$prior.BaseName+1}else{1}
if($n -gt 999){throw 'Command count exceeded'}
$tag='{0:D3}' -f $n
$file="$dir/commands/$tag.txt"
$receipt=if($Actions -match '(^| )end$'){"$dir/results/done.txt"}else{"$dir/results/$tag.status"}
$contents=if($dual){$Actions}else{@($Actions|ForEach-Object {"Host $_"})}
$s=[IO.File]::Open($file,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$bytes=[Text.Encoding]::ASCII.GetBytes(($contents -join [environment]::NewLine)+[environment]::NewLine);$s.Write($bytes,0,$bytes.Length)}finally{$s.Dispose()}
$timeout=(Get-Date).AddSeconds(180)
while((!(Test-Path $receipt) -or (Get-Item $receipt).Length -lt 2) -and (Get-Date) -lt $timeout){Start-Sleep -Milliseconds 300}
if(!(Test-Path $receipt)){throw "Command $tag pending, inspect events before retrying"}
$status=(Get-Content $receipt -Raw).Trim()
if($status -notin 'OK','finished'){throw "$tag $status"}
$tag
