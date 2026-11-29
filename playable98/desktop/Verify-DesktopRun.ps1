param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
$result=Get-Content "$r/result.json" -Raw|ConvertFrom-Json
function Require($value,$message){if(!$value){throw $message}}
Require ($result.Candidate -ceq $CandidateHash -and $result.Result -ceq 'PASS' -and $result.Transactions.Count -eq 4) 'Incomplete desktop result'
function Digest($rows){
    Require ($rows.Count -eq 16 -and @($rows.File|Sort-Object -Unique).Count -eq 16) 'Incomplete native save'
    [string[]]$lines=foreach($row in $rows){
        Require ($row.File -cmatch '^SaveObject\w+\.save$' -and $row.SHA256 -cmatch '^[0-9A-F]{64}$') 'Invalid save entry'
        "$($row.File) $($row.SHA256)"
    }
    [Array]::Sort($lines,[StringComparer]::Ordinal)
    $sha=[Security.Cryptography.SHA256]::Create()
    try{[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes(($lines -join [char]10)))).Replace('-','')}
    finally{$sha.Dispose()}
}
$actions=@();$boots=@();$stops=@()
foreach($tag in $result.Stages){
    Require ($tag -cmatch '^\d{3}-(Host|Join)-(seed|boot|stop|load|open|close|deposit|withdraw|snapshot)$') 'Unrecognized desktop evidence name'
    $role=$Matches[1];$op=$Matches[2]
    $d=Get-Content "$r/$tag.json" -Raw|ConvertFrom-Json
    if($op -eq 'boot'){
        Require ($d.Plugin -ceq $CandidateHash -and $d.Role -ceq $role -and $d.Executable -ieq "C:\HeroDual\$role\Wulin.exe") 'Unexpected executable'
        $boots+=@($d)
    }elseif($op -eq 'stop'){
        Require ($d.Requested -and !$d.Forced -and $d.ExitCode -eq 0) 'Game did not close normally'
        $stops+=@($d)
    }elseif($d.Readback){
        $v=$d.Readback
        Require ($v.Candidate -ceq $CandidateHash -and $v.Role -ceq $role -and $v.Action -ceq $op -and $v.Map -eq 1301 -and $v.PID -in $boots.PID) 'Unbound native observation'
        $png=[IO.File]::ReadAllBytes("$r/$tag.png")
        Require ($png.Length -gt 1024 -and $png[0] -eq 137 -and $png[1] -eq 80) 'Missing screenshot'
        $actions+=@($d)
    }
}
Require ($boots.Count -ge 6 -and $boots.Count -eq $stops.Count -and !(Compare-Object $boots $stops -Property RunId,PID)) 'Missing desktop process exit'
Require (@($actions.Readback.Campaign|Sort-Object -Unique).Count -eq 1) 'Multiple campaigns'
$cases=@(@('Host','deposit',1,0,1),@('Join','withdraw',1,1,0),@('Join','deposit',1,0,1),@('Host','withdraw',2,0,0))
$used=@()
foreach($i in 0..3){
    $c=$cases[$i];$t=$result.Transactions[$i];$rev=3+2*$i;$id=$t.Id;$role=$c[0]
    Require ($id -cmatch '^[a-f0-9]{32}$' -and $id -notin $used -and $t.Operation -ceq "$role $($c[1])" -and $t.Revision -eq $rev -and $t.ReaderPID -ne $t.WriterPID) 'Wrong receipt, order or writer/reader identity'
    $used+=$id
    $count=if($role -ceq 'Host'){$c[2]}else{$c[3]}
    $saved=@($actions|Where-Object {$_.Readback.PID -eq $t.WriterPID -and $_.Readback.Role -ceq $role -and $_.Readback.NativePills -eq $count -and ($_.Log -join "`n") -match "STASH98 SAVED receipt=$id slot=$($t.Slot) pills=$count" -and (Digest $_.Slot) -ceq $t.Slot})
    Require ($saved.Count -gt 0) 'Native writer evidence unavailable'
    foreach($side in 'Host','Join'){
        $want=if($side -ceq 'Host'){$c[2]}else{$c[3]}
        $match=@($actions|Where-Object {$v=$_.Readback;$p=$v.Panel;$v.Role -ceq $side -and $v.NativePills -eq $want -and $p.Local -eq $want -and $p.Revision -eq $rev -and $p.Open -and $p.Ready -and !$p.Pending -and $p.Reserved -eq 0 -and $p.Available -eq $c[4]})
        Require ($match.Count -gt 0) "Missing settled $side view at revision $rev"
        if($side -ceq $role){
            $fresh=@($match|Where-Object {$_.Readback.PID -eq $t.ReaderPID -and (Digest $_.Slot) -ceq $t.Slot -and ($_.Log -join "`n") -match "STASH98 LOADED process=[a-f0-9]{32} slot=$($t.Slot) pills=$want"})
            Require ($fresh.Count -gt 0) 'Missing independent native reload'
        }
        if($side -ceq 'Host'){Require (($match.Log -join "`n") -match "STASH98 FINAL id=$id ") 'Missing authoritative finalization'}
    }
}
"PASS four desktop receipts, native writer and fresh reader per receipt, both settled panels, normal test-process exits"
