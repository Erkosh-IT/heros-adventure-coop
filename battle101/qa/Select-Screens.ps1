param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Index)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
$ix=Get-Content $Index -Raw|ConvertFrom-Json
$shots=[ordered]@{Encounter=$ix.Encounter;Pilot=$ix.Pilot}
foreach($side in 'Host','Join'){
 $pid0=$ix.($side+'PID');$dir="$b/npc99-$($ix.After)-$side"
 $rows=@(foreach($file in Get-ChildItem $dir -Filter "battle101-$($ix.Policy)-$pid0-*.json"){
  $v=Get-Content $file.FullName -Raw|ConvertFrom-Json;$image=[IO.Path]::ChangeExtension($file.FullName,'png')
  if([guid]$v.Encounter -eq [guid]$ix.Encounter -and $v.PID -eq $pid0 -and $v.Stage -ceq 'action' -and (Test-Path $image)){[pscustomobject]@{v=$v;Image=$image}}
 })
 $hit=$rows|Where-Object {$_.v.Choice -cmatch '^attack:[1-9][0-9]*$'}|Select-Object -First 1
 if(!$hit -and $side -eq 'Host' -and $ix.Policy -eq 'gueststrike'){$hit=$rows|Where-Object {$_.v.Choice -like 'move:*'}|Select-Object -First 1}
 if(!$hit){throw "Missing $side authenticated action screenshot"}
 $shots[$side+'Action']=@{Action=$hit.v.Choice;Frame=$hit.v.Frame;File=$hit.Image.Substring($b.Length+1);SHA256=(Get-FileHash $hit.Image).Hash;PID=$pid0}
 $shots[$side+'Roaming']="npc99-$($ix.After)-$side/screen.png"
}
$prefix="$b/npc99-$($ix.After)-Join/panel101-outcome-$($ix.JoinPID)"
$v=Get-Content "$prefix.json" -Raw|ConvertFrom-Json
if(!$v.Panel.Visible -or @($v.Panel.Labels|Where-Object {$_.Name -eq 'Turn' -and $_.Value -ceq 'Victory'}).Count -ne 1){throw 'Rendered Join victory screen absent'}
$shots.JoinVictory=@{File=("$prefix.png").Substring($b.Length+1);SHA256=(Get-FileHash "$prefix.png").Hash;Frame=$v.Frame}
$shots|ConvertTo-Json -Depth 8|Set-Content "$b/battle101-screens-$($ix.Encounter).json" -Encoding UTF8
