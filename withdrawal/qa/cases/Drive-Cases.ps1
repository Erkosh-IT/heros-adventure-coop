param([Parameter(Mandatory)][string]$Run,[ValidateSet('A','B','C','D','E','Mid','H','Forest','S','Mixed')][string[]]$Cases=@('S','B','C','D','E','A','Mid','H','Forest','Mixed'),
      [switch]$End)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d="$r/results"
$mod=(Resolve-Path "$PSScriptRoot/../../..").Path
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
if((Split-Path $r) -cne "$mod\build" -or $lab.Scope -cne 'TheLastGame GSE 0.9.6 disposable withdrawal' -or
    !(Test-Path "$d/withdrawal-stages.json") -or (Test-Path "$d/done.txt") -or (Get-FileHash "$r/control/upgrade/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Qualified 096 pilot required'}
function Boot{
    $record=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
    if($record.RecordId -ne $boot.BootRecord -or $record.TimeCreated.ToUniversalTime().ToString('o') -cne $boot.BootUTC){throw 'Physical machine rebooted; stop'}
}
$snap='Host arm91 snapshot,Join arm91 snapshot,Host wait 2400,Host info,Join info,Host op92 export,Join op92 export'
function Stage([string]$commands,[string]$case,[string]$action,[string]$arm){
    Boot
    $last=Get-ChildItem "$r/commands" -File -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
    if(!(Test-Path "$d/$($last.BaseName).status")){throw 'Another stage is active'}
    $next='{0:D3}' -f (1+[int]$last.BaseName)
    if($action){
        $op=if($action -ceq 'request'){'withdraw'}else{'case96'}
        if(Test-Path "$r/control/stash-operation-$next.txt"){throw 'Stage operation already present'}
        if($op -ceq 'case96'){
            @{Case=$case;Action=$action;ArmTag=$arm}|ConvertTo-Json|Set-Content "$r/control/case96-$next.json"
        }
        $op|Set-Content "$r/control/stash-operation-$next.txt"
    }
    $tag=& "$mod/recovery/qa/Send92.ps1" -Run $r -Lines $commands
    if($tag -cne $next){throw 'Queue identity changed'}
    "$tag $case $action $commands"|Add-Content "$d/withdrawal-case-stages.txt"
    $until=[datetime]::UtcNow.AddMinutes(12)
    while(!(Test-Path "$d/$tag.status")){
        Boot
        if($commands -ceq 'Host end' -and (Test-Path "$d/done.txt")){
            if((Get-Content "$d/done.txt" -Raw).Trim() -cne 'finished'){throw 'Unexpected shutdown'}
            foreach($s in 'Host','Join'){
                $records=@(Get-ChildItem $d -Filter "$tag-$s-exit-*.txt")
                if($records.Count -ne 1 -or (Get-Content $records[0].FullName -Raw) -notmatch '^exit=0 '){throw "Unexpected final $s exit"}
            }
            return $tag
        }
        if((Test-Path "$d/done.txt") -or [datetime]::UtcNow -gt $until){throw "Stage $tag unfinished"}
        Start-Sleep 3
    }
    if((Get-Content "$d/$tag.status" -Raw).Trim() -cne 'OK'){throw "Game command failed $tag $case $action"}
    $tag
}
foreach($case in $Cases){
    $verdictPath="$d/withdrawal-verdict-$case.json"
    if($case -ceq 'S' -and (Test-Path $verdictPath) -and (Get-Content $verdictPath -Raw|ConvertFrom-Json).Candidate -cne $lab.Candidate){
        $verdictPath="$d/withdrawal-verdict-S-$($lab.Candidate.Substring(0,8).ToLowerInvariant()).json"
    }
    if(Test-Path $verdictPath){throw "Case $case already has verdict"}
    if($case -ceq 'Mixed'){
        $result=[ordered]@{Case='Mixed';Candidate=$lab.Candidate;Result='UNVERIFIED'}
        $events=Get-Content "$d/events.txt" -TotalCount 1
        $began=[datetimeoffset]::Parse(($events -split ' ')[0]).UtcDateTime
        if([datetime]::UtcNow -gt $began.AddMinutes(150) -or !(Test-Path "$d/withdrawal-movement-maps.json")){
            $result.Reason='Insufficient remaining guest time or missing matched-version control'
        }else{
            $switchAttempted=$false
            $mini='Host arm91 snapshot,Join arm91 snapshot,Host wait 2000,Host info,Join info,Host shot,Join shot'
            try{
                $control=Stage "Host op92 waitready,$mini" $case 'host-input'
                $switchAttempted=$true
                $switch=Stage 'Join close,Host op92 waitready' $case 'legacy'
                $old=Stage "Join restart,Join op92 menus,Host wait 8000,$mini" $case
                $probe=Stage "Host op92 waitready,Host wait 1000,$mini" $case 'host-input'
                $walkJoin=Stage "Join arm91 walk_33_7,Join wait 5500,$mini" $case
                $walkHost=Stage "Host arm91 walk_33_8,Host wait 5500,$mini" $case
                $controlLog=[IO.File]::ReadAllText("$d/$control-Host-LogOutput.log")
                $oldLog=[IO.File]::ReadAllText("$d/$old-Host-LogOutput.log")
                $probedLog=[IO.File]::ReadAllText("$d/$probe-Host-LogOutput.log")
                $mixedJoin=[IO.File]::ReadAllText("$d/$probe-Join-LogOutput.log")
                $pins=Get-Content "$d/mixed-$probe.json" -Raw|ConvertFrom-Json
                $controlPins=Get-Content "$d/mixed-$control.json" -Raw|ConvertFrom-Json
                $negotiation=[regex]::Matches($probedLog,'WITHDRAW NEGOTIATED role=Host session=[a-f0-9]{32} ready=(True|False)')
                $dispatch='DEPOSIT INPUT dispatch pid='+$pins.Host+' '
                if($controlPins.JoinPin -cne $lab.Candidate -or $controlPins.Ledger -cne $pins.Ledger -or $controlPins.Host -ne $pins.Host -or
                    $pins.JoinPin -cne '1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A' -or
                    !$controlLog.Contains('DEPOSIT REFUSED OR HELD') -or !$controlLog.Contains($dispatch) -or
                    !$probedLog.StartsWith($oldLog,[StringComparison]::Ordinal) -or !$probedLog.Substring($oldLog.Length).Contains($dispatch) -or
                    $probedLog.Substring($oldLog.Length) -match 'DEPOSIT (REFUSED OR HELD|INTENT|REMOVED)|WITHDRAW (RESERVED|FINALIZED)' -or
                    !$negotiation.Count -or $negotiation[$negotiation.Count-1].Groups[1].Value -cne 'False' -or
                    !$mixedJoin.Contains("Loading [Hero's Adventure Co-op Diagnostics 0.9.5]")){throw 'Mixed write-gate evidence differs'}
                foreach($side in 'Host','Join'){
                    $txt=if($side -ceq 'Host'){$probedLog}else{$mixedJoin}
                    $rows=[regex]::Matches($txt,"STASH VIEW role=$side [^\r\n]*")
                    if(!$rows.Count -or $rows[$rows.Count-1].Value -cnotmatch 'connected=True revision=1 rows=0 fault=\s*$'){throw "Mixed $side lost the shared read view"}
                }
                $joinWalk=& "$mod/collectibles/qa/Verify-RemoteWalk.ps1" -Run $r -Moving Join -Before $probe -After $walkJoin
                $hostWalk=& "$mod/collectibles/qa/Verify-RemoteWalk.ps1" -Run $r -Moving Host -Before $walkJoin -After $walkHost
                $result.Result='PASS';$result.JoinSHA256=$pins.JoinPin;$result.Control=$control;$result.JoinRestart=$old
                $result.Probe=$probe;$result.Campaign=$pins.Campaign;$result.UnchangedLedger=$pins.Ledger
                $result.JoinMoved=$joinWalk;$result.HostMoved=$hostWalk
            }catch{$result.Reason=$_.Exception.Message}
            finally{
                if($switchAttempted){
                    $back=Stage 'Host op92 waitready' $case 'restore-current'
                    $after=Stage "Join restart,Join op92 menus,Host wait 8000,$mini" $case
                    $restored=[IO.File]::ReadAllText("$d/$after-Host-LogOutput.log")
                    $lastCap=[regex]::Matches($restored,'WITHDRAW NEGOTIATED role=Host session=[a-f0-9]{32} ready=(True|False)')
                    if(!$lastCap.Count -or $lastCap[$lastCap.Count-1].Groups[1].Value -cne 'True'){throw 'Current-pair capability did not resume after mixed check'}
                    $result.Restored=$after
                }
            }
        }
        $result|ConvertTo-Json -Depth 5|Set-Content $verdictPath
        continue
    }
    if($case -ceq 'S'){
        $previous=(Get-Content "$d/withdrawal-stages.json" -Raw|ConvertFrom-Json).Reload
        $saved=Stage "Host op92 save,Join op92 save,Host wait 6000,$snap" $case
        $fresh=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 6500,$snap" 'Title' 'install'
        $verdict=& "$PSScriptRoot/Verify-Resave.ps1" -Run $r -Before $previous -Saved $saved -Reload $fresh
        $verdict|ConvertTo-Json -Depth 6|Set-Content $verdictPath
        continue
    }
    if($case -ceq 'Forest'){
        '1400'|Set-Content "$r/control/nav-map.txt"
        $start=Stage "Host close,Join close,Host seed91 forest same,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 4000,$snap" $case 'forest'
        Boot
        $seq=& "$r/verifiers/Drive-PersonalObject.ps1" -Run $r -Object bush -Before $start -First Join
        $p=& "$r/verifiers/Verify-PersonalLoot.ps1" -Run $r -Object Bush -FirstRole Join -Before $seq.Before -First $seq.First -Both $seq.Both -Repeated $seq.Repeat -Saved $seq.Save -Reload $seq.Reload
        $p|ConvertTo-Json -Depth 7|Set-Content "$d/withdrawal-verdict-Forest.json"
        Boot
        $moves=& "$r/verifiers/Drive-PersonalMaps.ps1" -Run $r -Before $seq.Reload
        $moves|ConvertTo-Json -Depth 7|Set-Content "$d/withdrawal-movement-maps.json"
        continue
    }
    '1301'|Set-Content "$r/control/nav-map.txt"
    $before=Stage "Host close,Join close,Host op92 waitready,Host restart,Join restart,Host op92 menus,Join op92 menus,Host wait 5500,$snap" $case 'restore'
    $cut=$retry=$replay=$null
    if($case -ceq 'H'){
        $saved=Stage "Host op92 waitready,Host wait 10000,Host wait 5000,$snap" $case 'request'
        $final=Stage "Join close,Join restart,Join op92 menus,Host wait 8000,$snap" $case
        $replay=Stage "Host op92 waitready,Host wait 2500,$snap" $case 'traffic'
        $retry=Stage "Host op92 waitready,Host wait 3500,$snap" $case 'request'
    }elseif($case -ceq 'E'){
        $saved=Stage "Host op92 waitready,Host wait 10000,Host wait 5000,$snap" $case 'request'
        $arm=Stage 'Host op92 waitready' $case 'arm'
        $cut=Stage 'Join close,Join restart,Join op92 menus,Host op92 waitready' $case 'wait' $arm
        $final=Stage "Host restart,Host op92 menus,Host wait 6000,$snap" $case
    }else{
        $cut=Stage 'Host op92 waitready' $case 'cut'
        if($case -cin 'A','B'){
            $saved=Stage "Host restart,Host op92 menus,Host wait 10000,Host wait 5000,$snap" $case
            $final=Stage "Join close,Join restart,Join op92 menus,Host wait 6500,$snap" $case
        }else{
            $final=Stage "Join restart,Join op92 menus,Host wait 6500,$snap" $case
            if($case -cin 'C','Mid'){$retry=Stage "Host op92 waitready,Host wait 3500,$snap" $case 'request'}
        }
    }
    $proof=& "$PSScriptRoot/Verify-Case.ps1" -Run $r -Case $case -Before $before -Final $final -Cut $cut -Replay $replay -Retry $retry
    $proof|ConvertTo-Json -Depth 5|Set-Content "$d/withdrawal-verdict-$case.json"
}
if($End){
    $last=Stage 'Host end' 'shutdown'
    $summary=@(foreach($key in 'A','B','C','D','E','F','G','H','Mid'){
        $sources=switch($key){F{@('B')};G{@('C','D')};default{@($key)}}
        $files=@($sources|ForEach-Object {"withdrawal-verdict-$_.json"})
        $pass=@($files|Where-Object {!(Test-Path "$d/$_") -or (Get-Content "$d/$_" -Raw|ConvertFrom-Json).Result -cne 'PASS'}).Count -eq 0
        [pscustomobject]@{Window=$key;Result=if($pass){'PASS'}else{'UNVERIFIED'};Sources=$files}
    })
    @{Candidate=$lab.Candidate;FinalStage=$last;PhysicalBoot=$boot.BootRecord;HostExit=0;JoinExit=0;Windows=$summary}|
        ConvertTo-Json -Depth 6|Set-Content "$d/withdrawal-case-summary.json"
}
