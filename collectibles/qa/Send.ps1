param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Lines,[switch]$Queue)
$ErrorActionPreference='Stop'
$d=(Resolve-Path $Run).Path
if((Split-Path $d) -ne (Resolve-Path "$PSScriptRoot/../../build").Path -or !(Test-Path "$d/control/collectible-lab.json") -or (Test-Path "$d/results/done.txt")){throw 'Running collectible lab required'}
$list=$Lines -split ','
foreach($entry in $list){if($entry -cnotmatch '^(Host|Join) (info|shot|close|restart|end|menus|save91|deploy91|receipt|arm91 (snapshot|cut|walk_\d+_\d+)|trace91 (start|stop)|seed91 (shrine|forest) (new|same)|wait \d{1,5}|click \d{1,4} \d{1,4}|key \d{1,3} \d{1,4})$'){throw "Unexpected game action $entry"}}
$num=1+@(Get-ChildItem "$d/commands" -File|Where-Object Name -match '^\d{3}\.txt$').Count
$tag='{0:D3}' -f $num
$file="$d/commands/$tag.txt"
$stream=[IO.File]::Open($file,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$bytes=[Text.Encoding]::ASCII.GetBytes(($list -join [Environment]::NewLine)+[Environment]::NewLine);$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
if($Queue){return $tag}
$status=if($list -match ' end$'){"$d/results/done.txt"}else{"$d/results/$tag.status"}
$end=(Get-Date).AddMinutes(6)
while(!(Test-Path $status) -and (Get-Date) -lt $end){Start-Sleep -Milliseconds 500}
if(!(Test-Path $status)){throw "Pending command $tag"}
$result=(Get-Content $status -Raw).Trim()
if($result -notin 'OK','finished'){throw "$tag $result"}
$tag
