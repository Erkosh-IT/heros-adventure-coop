param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Pilot,[Parameter(Mandatory)][string]$Core)
$ErrorActionPreference='Stop'
$b=Join-Path (Resolve-Path $Run) 'results'
function ReadJson($path){Get-Content -Raw -Encoding UTF8 -LiteralPath $path|ConvertFrom-Json}
function Check($value,$message){if(!$value){throw $message}}
$r=ReadJson "$b/battle101-release-reconnect.json"
Check ($r.Pilot -ceq $Pilot -and $r.Status -ceq 'PASS' -and $r.ReplayedNativeActions -eq 0) 'Missing final-pin reconnect verdict'
$rows=@{}
foreach($role in 'Host','Join'){
    $install=ReadJson "$b/battle100-$role-$($Pilot.Substring(0,12))-installed.json"
    Check ($install.Pilot -ceq $Pilot -and $install.Candidate -ceq $Core) "Wrong $role build"
    foreach($step in 'Before','After'){
        $tag=[string]$r.$step
        Check ($tag -match '^\d{3,}$') 'Invalid capture number'
        $v=ReadJson "$b/npc99-$tag-$role/readback.json"
        Check ($v.Role -ceq $role -and $v.Candidate -ceq $Core -and $v.PID -gt 0) "Missing $role identity at $tag"
        $rows[$role+$step]=$v
    }
}
$h=$rows.HostBefore;$j=$rows.JoinBefore;$last=$rows.HostAfter;$fresh=$rows.JoinAfter
Check ($h.PID -eq $last.PID -and $j.PID -ne $fresh.PID -and $h.PID -notin @($j.PID,$fresh.PID)) 'Expected persistent Host and fresh Join'
Check (@($rows.Values.Campaign | Select-Object -Unique).Count -eq 1) 'Campaign changed'
$start=$h.Battle.ActionGate | ConvertFrom-Json
$end=$last.Battle.ActionGate | ConvertFrom-Json
$remote=$fresh.Battle.ActionGate | ConvertFrom-Json
Check ([guid]$start.Encounter -eq [guid]$r.Encounter -and $start.Encounter -ceq $end.Encounter -and $end.Encounter -ceq $remote.Encounter) 'Encounter changed'
Check ($start.State -ceq 'Offered' -and $end.State -ceq 'Held' -and $remote.State -ceq 'Held') 'Outstanding turn was not held'
Check ($start.NativeRequests -gt 0 -and $end.NativeRequests -eq $start.NativeRequests) 'Native action count changed'
Check (@($start.History).Count -gt 0 -and (ConvertTo-Json -InputObject $start.History -Depth 8 -Compress) -ceq (ConvertTo-Json -InputObject $end.History -Depth 8 -Compress)) 'Committed native receipts changed'
Check ($h.Battle.HostState -ceq $last.Battle.HostState -and $last.Battle.HostState -ceq $fresh.Battle.RemoteState) 'Pending native turn diverged'
Check (($last.Battle.HostState | ConvertFrom-Json).turn -eq -1) 'Expected held Join fighter'
"PASS original receipts, native pending turn and reservation survived Join restart"
