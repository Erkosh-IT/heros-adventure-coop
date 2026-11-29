param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path){throw 'Unknown lab'}
$f="$r/control/Save92-Guest.ps1"
if((Get-FileHash $f).Hash -cne '66338A8DC098F77400628383366DA48AEBCA47B2FF4EB44FEF84CEA6CF7DB23B'){throw 'Inspect changed stock-menu driver first'}
$t=[IO.File]::ReadAllText($f);$start=$t.IndexOf('    $native=Get-Content');$end=$t.IndexOf('    if(Test-Path "$out.json")')
if($start -lt 0 -or $end -le $start){throw 'Menu guards missing'}
$t=$t.Substring(0,$start)+@"
    `$cfg=Get-Content "`$PSScriptRoot/npc99.json" -Raw|ConvertFrom-Json
    `$last=Get-ChildItem 'C:\HeroResults' -Directory -Filter "npc99-???-`$Role" | Where-Object {Test-Path "`$(`$_.FullName)/readback.json"}| Sort-Object Name|Select-Object -Last 1
    `$s=Get-Content "`$(`$last.FullName)/readback.json" -Raw|ConvertFrom-Json
    if(`$s.Candidate -cne `$cfg.Candidate -or `$s.Role -cne `$Role -or `$s.PID -ne `$id -or `$s.Native.Map -notin 1101,1103,1104,1105,1106,1107,1108 -or `$s.Native.Dialogue -or `$s.Native.Story -or !`$s.Native.Control -or `$s.Panel.Pending){throw 'Need matching idle candidate on this guest'}
    `$mapId=`$s.Native.Map
"@+[environment]::NewLine+$t.Substring($end)
$t=$t.Replace('Building=$buildingId;','')
[IO.File]::WriteAllText("$r/control/Guest-Manual99.ps1",$t,[Text.UTF8Encoding]::new($true))
Copy-Item "$PSScriptRoot/Guest-Npc99.ps1" "$r/control" -Force
