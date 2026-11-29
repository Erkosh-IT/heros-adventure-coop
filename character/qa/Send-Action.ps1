param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string[]]$Actions)
$ErrorActionPreference='Stop'
$base=(Resolve-Path (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'build')).Path
$dir=(Resolve-Path -LiteralPath $Run).Path
if((Split-Path $dir) -ne $base -or (Split-Path $dir -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$'){throw 'Expected a dual-test run'}
if(!(Test-Path -LiteralPath "$dir/control/character-release.json")){throw 'Expected a prepared character test'}
if(Test-Path "$dir/results/done.txt"){throw 'Guest already finished'}
foreach($action in $Actions){
    if($action -cmatch '^Host frame-(baseline|candidate|restore)$' -and (Test-Path -LiteralPath "$dir/control/performance/Stage-Stopped.ps1")){continue}
    if($action -cnotmatch '^(Host|Join) (info|shot|burst|performance|newgame|opening|close|restart|end|wait [0-9]{1,5}|key [0-9]{1,3} [0-9]{1,4}|click [0-9]{1,4} [0-9]{1,4})$'){throw "Unsupported test action: $action"}
}
$last=Get-ChildItem -LiteralPath "$dir/commands" -File|Where-Object Name -match '^\d{3}\.txt$'|Sort-Object Name|Select-Object -Last 1
$number=if($last){1+[int]$last.BaseName}else{1}
if($number -gt 999){throw 'Command range exhausted'}
$id='{0:D3}' -f $number
$temp=Join-Path "$dir/commands" ([guid]::NewGuid().ToString('N')+'.tmp')
[IO.File]::WriteAllLines($temp,$Actions,[Text.UTF8Encoding]::new($false))
[IO.File]::Move($temp,"$dir/commands/$id.txt")
$end=$Actions -match ' end$'
$receipt=if($end){"$dir/results/done.txt"}else{"$dir/results/$id.status"}
$until=(Get-Date).AddSeconds(160)
while(!(Test-Path $receipt) -and (Get-Date) -lt $until){Start-Sleep -Milliseconds 200}
if(!(Test-Path $receipt)){throw "Command $id is pending. Check events.txt before retrying."}
$status=(Get-Content $receipt -Raw).Trim()
if($status -notin 'OK','finished'){throw "$id $status"}
"Completed $id. Evidence: $dir/results"
