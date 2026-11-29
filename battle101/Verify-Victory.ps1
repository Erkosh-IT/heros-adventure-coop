param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Core,[Parameter(Mandatory)][string]$Pilot,
      [Parameter(Mandatory)][string]$FinalPair,[switch]$RequireBothHits)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$b="$r/results"
function Json($file){Get-Content -Encoding UTF8 -Raw -LiteralPath $file|ConvertFrom-Json}
function Need($condition,$message){if(!$condition){throw $message}}
[xml]$lab=Get-Content "$r/Dual.wsb" -Raw
Need ($lab.Configuration.Networking -ceq 'Disable' -and $lab.Configuration.ClipboardRedirection -ceq 'Disable') 'Expected offline lab'
$records=@{}
foreach($role in 'Host','Join'){
    $pin=Json "$b/battle100-$role-$($Pilot.Substring(0,12))-installed.json"
    $records[$role]=Json "$b/npc99-$FinalPair-$role/readback.json"
    $v=$records[$role]
    Need ($pin.Pilot -ceq $Pilot -and $pin.Candidate -ceq $Core -and $v.Role -ceq $role -and $v.Candidate -ceq $Core -and $v.PID -gt 0) "Wrong $role build or process"
}
$h=$records.Host
$j=$records.Join
Need ($h.PID -ne $j.PID -and $h.Campaign -ceq $j.Campaign) 'Expected distinct paired clients'
$trace=@(Get-Content "$b/npc99-$FinalPair-Host/battle100.ndjson" | ForEach-Object {$_|ConvertFrom-Json} | Where-Object pid -eq $h.PID)
$end=@($trace|Where-Object {$_.kind -ceq 'battle-complete' -and $_.details -ceq 'Win'})
Need ($end.Count -eq 1) 'Expected one native Host victory in the captured process'
$id=[guid]$end[0].encounter
$indices=@(Get-ChildItem $b -File -Filter "battle101-$($Pilot.Substring(0,8))-*strike.json" |
    ForEach-Object {Json $_.FullName} | Where-Object {
        $_.Core -ceq $Core -and $_.Pilot -ceq $Pilot -and $_.HostPID -eq $h.PID -and $_.JoinPID -eq $j.PID -and
        $_.Encounter -and [guid]$_.Encounter -eq $id -and $FinalPair -in @($_.Return,$_.After)
    })
Need ($indices.Count -eq 1) 'No unique deployment and run index for these two captured processes'
$events=@($trace|Where-Object {$_.encounter -and [guid]$_.encounter -eq $id})
Need (@($events|Where-Object kind -ceq 'battle-start').Count -eq 1) 'Expected one Host battle start'
$joinTrace=@(Get-Content "$b/npc99-$FinalPair-Join/battle100.ndjson"|ForEach-Object {$_|ConvertFrom-Json}|Where-Object pid -eq $j.PID)
Need (@($joinTrace|Where-Object kind -ceq 'battle-start').Count -eq 0) 'Join started an independent native battle'
$native=@($events|Where-Object kind -ceq 'state'|ForEach-Object details)
$short=$id.ToString('N')
$remote=@(foreach($l in Get-Content "$b/npc99-$FinalPair-Join/BepInEx.log" -Encoding UTF8){
    if($l -cmatch "BATTLE100 REMOTE encounter=$short revision=(\d+) native=(.+)$"){[pscustomobject]@{Revision=[long]$Matches[1];Native=$Matches[2]}}
})
Need ($remote.Count -gt 1) 'Expected multiple authenticated remote snapshots'
$revision=0;$ended=$false
foreach($rec in $remote){
    Need ($rec.Revision -gt $revision -and $rec.Native -cin $native) 'Snapshot diverged or reordered'
    $revision=$rec.Revision
    $st=$rec.Native|ConvertFrom-Json
    if($st.outcome -ceq 'Win'){$ended=$true}
}
if(!$ended){
    foreach($l in Get-Content "$b/npc99-$FinalPair-Join/BepInEx.log" -Encoding UTF8){
        if($l -cmatch "BATTLE100 CLOSED encounter=$short native=(.+)$" -and $Matches[1] -cin $native){
            $terminal=$Matches[1]|ConvertFrom-Json
            if($terminal.outcome -ceq 'Win'){$ended=$true}
        }
    }
}
Need $ended 'Join did not receive the native Win'
$gate=$h.Battle.ActionGate|ConvertFrom-Json
$history=@($gate.History|Where-Object {[guid]$_.Encounter -eq $id -and $_.Actor -eq -1})
Need ($history.Count -ge 2 -and @($history|Group-Object Ticket|Where-Object Count -ne 1).Count -eq 0 -and @($history.Activation|Select-Object -Unique).Count -ge 2) 'Multiple uniquely committed Join turns required'
$hits=@($history|Where-Object {$_.Choice -ceq ('attack:'+ $_.Target) -and $_.Target -gt 0 -and $_.HPBefore -gt $_.HPAfter -and $_.DamageEvents -gt 0 -and $_.Event -ne 0})
Need ($hits.Count -gt 0) 'Missing native Join cast and independent HP change'
$target=$hits[0].Target
$damages=@($events|Where-Object {$_.kind -ceq 'damage' -and $_.details.target -eq $target -and $_.details.amount -gt 0}|ForEach-Object details)
Need (@($damages|Where-Object actor -eq -1).Count -gt 0) 'Missing guest damage callback'
$main=($h.Battle.Personal|ConvertFrom-Json).InstanceId
$hostDamaged=@($damages|Where-Object actor -eq $main).Count -gt 0
Need (@($events|Where-Object {$_.kind -ceq 'cast' -and $_.details.actor -eq $main}).Count -gt 0) 'Missing native Host action'
$seenEnemyDefeated=$false
foreach($rec in $remote){$st=$rec.Native|ConvertFrom-Json;foreach($row in $st.actors){if($row[0] -eq $target -and $row[6] -le 0){$seenEnemyDefeated=$true}}}
if(!$seenEnemyDefeated -and $terminal){foreach($row in $terminal.actors){if($row[0] -eq $target -and $row[6] -le 0){$seenEnemyDefeated=$true}}}
Need $seenEnemyDefeated 'No replicated defeated native enemy'
Need ($h.Native.Control -and $j.Native.Control -and $h.Native.Roaming -and $j.Native.Roaming -and $h.Native.Map -gt 0 -and $j.Native.Map -gt 0) 'Missing native return to usable roaming'
$report=[ordered]@{Core=$Core;Pilot=$Pilot;Encounter=$id;HostPID=$h.PID;JoinPID=$j.PID;FinalPair=$FinalPair;JoinConfirmed=$history;HitCallbacks=$damages;BothDamagedSameEnemy=$hostDamaged;NativeOutcome='Win';MatchingJoinStates=$remote.Count;ReturnMaps=@($h.Native.Map,$j.Native.Map)}
$report|ConvertTo-Json -Depth 6|Set-Content "$b/battle101-victory-$short.json" -Encoding UTF8
if($RequireBothHits){Need $hostDamaged 'Host has no verified damage against the same enemy'}
Write-Host "PASS real repeated Join turns, native damage, Win and paired roaming. Both damaged the same enemy = $hostDamaged"
