$ErrorActionPreference='Stop'
$m=(Resolve-Path "$PSScriptRoot/../..").Path
$bundle=(Resolve-Path "$m/../test-install/Wulin_Data/StreamingAssets/aa/StandaloneWindows64/map_assets_all.bundle").Path
if((Get-FileHash $bundle).Hash -cne '1529B488B3976FB219172967E14183FBAA08E98C8BF796FB522207B05138D180'){throw 'Unexpected map bundle'}
Add-Type -Path "$m/character/research/InspectClip.cs"
Add-Type -Path "$m/interaction/research/MapAssetIndex.cs"
$map=[MapAssetIndex]::new([HeroClipInspector]::new($bundle))
$layers=@{}
$summary=foreach($e in $map.MapComponents(8,'Map_1400')){
    $raw=$map.Raw($e)
    $path=$map.PathOf([BitConverter]::ToInt64($raw,4))
    $n=[BitConverter]::ToInt32($raw,16)
    if($n -lt 0 -or 20+32*$n -gt $raw.Length){throw "Invalid tile count in $path"}
    $cells=@{}
    for($i=0;$i -lt $n;$i++){
        $at=20+32*$i
        $x=[BitConverter]::ToInt32($raw,$at)
        $y=[BitConverter]::ToInt32($raw,$at+4)
        $z=[BitConverter]::ToInt32($raw,$at+8)
        if(!$z){$cells["$x,$y"]=$true}
    }
    $layers[$path]=$cells
    "$path pathID=$($e.id) tiles=$n z0cells=$($cells.Count)"
}
$summary|Set-Content "$PSScriptRoot/forest-layers.txt" -Encoding UTF8
$ground=$layers['Map_1400/Ground0']
$blocks=$layers['Map_1400/_Block']
if(!$ground -or !$blocks){throw 'Inspect forest-layers.txt for ground and block tilemaps'}
# Exclude all positively blocking authored object anchors. Actual live object
# footprints, NPCs, event conditions and dynamic collision require QA readback.
foreach($o in $map.MapComponents(4,'Map_1400')){
    $f=$map.Fields($o,@('m_pos','mCanBlock','blockwidth','blockheight','buildingType','passPos'))
    if($f['/mCanBlock'] -eq '1'){
        $blocks["$($f['/m_pos/x']),$($f['/m_pos/y'])"]=$true
    }
}
foreach($avoidBerryTrigger in $true,$false){
$q=[Collections.Generic.Queue[string]]::new()
$q.Enqueue('3,8')
$prev=@{'3,8'=$null}
$end=$null
while($q.Count){
    $cur=$q.Dequeue()
    $x,$y=$cur.Split(',')|ForEach-Object {[int]$_}
    if([Math]::Abs($x-34)+[Math]::Abs($y-5) -eq 1){$end=$cur;break}
    foreach($v in @(@(1,0),@(0,1),@(0,-1),@(-1,0))){
        $nx=$x+$v[0];$ny=$y+$v[1];$n="$nx,$ny"
        if($prev.ContainsKey($n) -or !$ground.ContainsKey($n) -or $blocks.ContainsKey($n) -or
          ($avoidBerryTrigger -and $nx -eq 10 -and $ny -ge 2 -and $ny -le 9)){continue}
        $prev[$n]=$cur;$q.Enqueue($n)
    }
}
$route=@()
while($end){$route+=@($end);$end=$prev[$end]}
[array]::Reverse($route)
$label=if($avoidBerryTrigger){'avoid'}else{'ordinary'}
@("Origin=3,8 building=6 target=34,5 AvoidStarterBerryArea=$avoidBerryTrigger reachable=$($prev.Count) BFSpath=$($route.Count)")+
    $route|Set-Content "$PSScriptRoot/forest-route-$label.txt" -Encoding UTF8
"$label cells on candidate route: $($route.Count)"
}
