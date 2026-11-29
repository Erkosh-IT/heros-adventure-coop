param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)]$Index)
$b=Join-Path $Run 'results'
$events=Get-Content -LiteralPath "$b/events.txt"
function Began($tag,$role,$operation){
    $pattern="^(\S+) $tag $role $operation$"
    foreach($line in $events){if($line -cmatch $pattern){return [DateTimeOffset]::Parse($Matches[1])}}
    throw "Missing timing event $tag $role $operation"
}
function Captured($tag,$role){
    $r=Get-Content -Raw -LiteralPath "$b/npc99-$tag-$role/readback.json" | ConvertFrom-Json
    if($r.PID -ne $Index.($role+'PID') -or !$r.Utc){throw "Wrong timing readback $tag $role"}
    [DateTimeOffset]::Parse($r.Utc)
}
function Seconds($begin,$end){[Math]::Round(($end-$begin).TotalSeconds,2)}
$metrics=[ordered]@{}
foreach($role in 'Host','Join'){
    if($Index.Started){
        $launch=Began $Index.Started $role 'restart'
        $metrics[$role+'LaunchToRoamingReadbackSeconds']=Seconds $launch (Captured $Index.Seed $role)
    }
}
$start=Began $Index.Start Host '.+'
$end=Captured $Index.After Join
$metrics.DuelCommandToFinalPairedEvidenceSeconds=Seconds $start $end
if($Index.Started){$metrics.LaunchToFinalPairedEvidenceSeconds=Seconds (Began $Index.Started Host 'restart') $end}
$metrics
