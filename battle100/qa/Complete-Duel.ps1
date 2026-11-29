param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
$b="$r/results"
$index=Get-Content "$b/battle100-index.json" -Raw|ConvertFrom-Json
if($index.Candidate -cne $CandidateHash -or !$index.Confirmed -or $index.Status -cne 'AWAIT_OUTCOME'){throw 'The trial must have confirmed independent actions before checking settlement'}
foreach($n in 1..8){
    $tag=& "$PSScriptRoot/Send100.ps1" -Run $r -Lines 'Host npc99 pair' -Wait
    $h=Get-Content "$b/npc99-$tag-Host/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
    $j=Get-Content "$b/npc99-$tag-Join/readback.json" -Raw -Encoding UTF8|ConvertFrom-Json
    if($h.Candidate -cne $CandidateHash -or $j.Candidate -cne $CandidateHash){throw 'Unexpected candidate'}
    $confirmed=Get-Content -Raw "$b/npc99-$($index.Confirmed)-Host/readback.json"|ConvertFrom-Json
    $enc=([guid](($confirmed.Battle.ActionGate|ConvertFrom-Json).Encounter)).ToString()
    $settled=@(Get-Content -Encoding UTF8 "$b/npc99-$tag-Host/battle100.ndjson"|ForEach-Object {$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $h.PID -and $_.kind -ceq 'battle-complete' -and $_.encounter -ceq $enc})
    if($settled.Count -ne 1 -or !$j.Native.Control){continue}
    if($settled[0].details -cne 'Lose' -and ($h.Native.Map -ne 20310 -or !$h.Native.Control)){continue}
    & "$PSScriptRoot/Verify-Duel.ps1" -Run $r -CandidateHash $CandidateHash -FinalPair $tag
    $v=Get-Content "$b/battle100-duel-verdict.json" -Raw|ConvertFrom-Json
    if(!$v.ProvenSharedNativeBattle -or !$v.NativeReturn.Join){throw 'The native outcome and return were not proven'}
    foreach($pair in @{'index'='index';'verdict'='duel-verdict'}.GetEnumerator()){
        [IO.File]::Copy("$b/battle100-$($pair.Value).json","$b/battle100-primary-$($pair.Key).json",$false)
    }
    if(!$v.NativeReturn.Host){
        Write-Host 'Confirmed shared defeat. Host is in native defeat settlement. Progression from the defeat screen and any subsequent save reload have separate evidence.'
        return
    }
    $after=& "$PSScriptRoot/Send100.ps1" -Run $r -Lines 'Host npc99 aftertrial,Host npc99 talk_20047,Join npc99 talk_20047,Host wait 1800,Host npc99 pair' -Wait
    & "$PSScriptRoot/Verify-Return.ps1" -Run $r -Pair $after
    return
}
throw 'Paired native return and delivered terminal sample were not observed'
