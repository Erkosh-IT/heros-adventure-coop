function Test-UiSharedWin($results,$tag,$encounter){
 $hd="$results/npc99-$tag-Host";$jd="$results/npc99-$tag-Join"
 $h=Get-Content "$hd/readback.json" -Raw|ConvertFrom-Json;$j=Get-Content "$jd/readback.json" -Raw|ConvertFrom-Json
 if(!$h.Native.Control -or !$j.Native.Control -or $h.PID -eq $j.PID){return $false}
 $id=[guid]$encounter;$trace=@(Get-Content "$hd/battle100.ndjson" -Encoding UTF8|ForEach-Object{$_|ConvertFrom-Json}|Where-Object {$_.pid -eq $h.PID -and $_.encounter -and [guid]$_.encounter -eq $id})
 $win=@($trace|Where-Object {$_.kind -ceq 'battle-complete' -and $_.details -ceq 'Win'})
 $depart=@($trace|Where-Object {$_.kind -ceq 'battle-leave' -and $_.details -ceq 'Win'})
 $pattern='BATTLE100 CLOSED encounter='+$id.ToString('N')+' native=(.+)$'
 $lines=@(Select-String -Path "$jd/BepInEx.log" -Pattern $pattern)
 if($win.Count -ne 1 -or $depart.Count -ne 1 -or $lines.Count -ne 1){return $false}
 $raw=$lines[0].Matches[0].Groups[1].Value.Trim()
 ($raw|ConvertFrom-Json).outcome -ceq 'Win' -and @($trace|Where-Object {$_.kind -ceq 'state' -and $_.details -ceq $raw}).Count -ge 1
}
