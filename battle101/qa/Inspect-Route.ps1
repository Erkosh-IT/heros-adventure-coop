param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Paired)
$ErrorActionPreference='Stop'
$b=Join-Path (Resolve-Path $Run) 'results'
$v=Get-Content "$b/npc99-$Paired-Host/readback.json" -Raw|ConvertFrom-Json
$s=$v.Battle.HostState|ConvertFrom-Json;$nav=$v.Battle.Driver.Route
if(!$nav -or $nav.Target -ne 20841 -or @($s.actors).Count -ne 3){throw 'Missing bound native physician tile set'}
$set=@{};foreach($cell in $nav.Cells){$set["$($cell[0]),$($cell[1])"]=$true}
$dx=0,1,0,-1;$dy=1,0,-1,0
$ex=$nav.Enemy[0];$ey=$nav.Enemy[1];$goals=@()
for($i=0;$i -lt 4;$i++){$x=$ex+$dx[$i];$y=$ey+$dy[$i];if($set.ContainsKey("$x,$y")){$goals+="$x,$y"}}
$report=@{Pilot=(Get-Content "$Run/control/battle100-pilot.json" -Raw|ConvertFrom-Json).Pilot;Pair=$Paired;Cells=$set.Count;Enemy=$nav.Enemy;Adjacent=$goals;Roles=@{}}
foreach($row in $s.actors|Where-Object {$_[2] -eq 0}){
 $origin="$($row[4]),$($row[5])";$prev=@{};$q=[Collections.Generic.Queue[string]]::new();$q.Enqueue($origin);$prev[$origin]='';$reached=$null
 while($q.Count){
   $current=$q.Dequeue();if($goals -contains $current){$reached=$current;break}
   $pos=$current.Split(',')
   for($i=0;$i -lt 4;$i++){$x=[int]$pos[0]+$dx[$i];$y=[int]$pos[1]+$dy[$i];$key="$x,$y";if(!$prev.ContainsKey($key) -and $set.ContainsKey($key)){$prev[$key]=$current;$q.Enqueue($key)}}
 }
 $path=@();$p=$reached;while($p){$path=@($p)+$path;$p=$prev[$p]}
 $report.Roles[[string]$row[0]]=@{From=$origin;Access=$null -ne $reached;Path=$path}
}
$report|ConvertTo-Json -Depth 7
