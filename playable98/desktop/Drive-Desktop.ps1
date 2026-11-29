[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,
      [pscredential]$HostCredential,[pscredential]$JoinCredential)
$ErrorActionPreference='Stop'
$creds=@{Host=$HostCredential;Join=$JoinCredential}
foreach($side in 'Host','Join'){
    if(!$creds[$side]){
        $account="$env:COMPUTERNAME\Hero$side"
        $secret=Read-Host "Existing password for $account" -AsSecureString
        if(!$secret.Length){throw "Missing $side test password"}
        $creds[$side]=[pscredential]::new($account,$secret)
    }
}
$roles='Host','Join';$workers=@{};$errors=@{};$running=@{};$script:step=0
$campaign=$null;$receipts=@();$stage='start'
$run=[guid]::NewGuid().ToString('N')
$out=[IO.Directory]::CreateDirectory("$PSScriptRoot/../../build/stash98-desktop-$run").FullName
$summary=[ordered]@{Candidate=$CandidateHash;Run=$run;Result='FAIL';Stages=@();Transactions=@()}
function Worker($role){
    $cred=$creds[$role]
    if($cred.UserName -ine "$env:COMPUTERNAME\Hero$role"){throw "Wrong credential identity for $role"}
    $s=[Diagnostics.ProcessStartInfo]::new()
    $s.FileName=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $s.Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File C:\HeroDual\Control\Playable98\RoleWorker.ps1 -Role $role -Pin $CandidateHash"
    $s.WorkingDirectory=[Environment]::SystemDirectory;$s.UserName="Hero$role";$s.Domain=$env:COMPUTERNAME
    $s.Password=$cred.Password;$s.LoadUserProfile=$true;$s.UseShellExecute=$false;$s.CreateNoWindow=$true
    $s.RedirectStandardInput=$s.RedirectStandardOutput=$s.RedirectStandardError=$true
    [Diagnostics.Process]::Start($s)
}
function Act($role,$op){
    $script:step++
    $tag='{0:D3}-{1}-{2}' -f $script:step,$role,$op
    $p=$workers[$role];$p.StandardInput.WriteLine($op);$p.StandardInput.Flush()
    $task=$p.StandardOutput.ReadLineAsync()
    if(!$task.Wait(235000)){throw "Worker timed out: $tag"}
    if(!$task.Result){throw "Worker closed: $tag"}
    $msg=$task.Result |ConvertFrom-Json
    if(!$msg.Ok){throw "$tag $($msg.Error)"}
    $data=$msg.Data
    if($data.Shot){
        $png=[Convert]::FromBase64String($data.Shot)
        if($png.Length -lt 1024 -or $png.Length -gt 12MB -or $png[0] -ne 137){throw 'Invalid screenshot'}
        [IO.File]::WriteAllBytes("$out/$tag.png",$png);$data.PSObject.Properties.Remove('Shot')
        if($data.Readback.PID -ne $running[$role].PID -or $data.Readback.Role -cne $role -or $data.Readback.Candidate -cne $CandidateHash){throw 'Readback process mismatch'}
    }
    $data|ConvertTo-Json -Depth 7|Set-Content "$out/$tag.json" -Encoding UTF8
    $summary.Stages+=@($tag);Write-Host $tag
    if($op -eq 'boot'){$running[$role]=$data}
    if($op -eq 'stop'){$running.Remove($role)}
    $data
}
function Pair([int]$hp,[int]$jp,[int]$stock,[int]$rev){
    $end=[datetime]::UtcNow.AddSeconds(60)
    do{
        $states=@{}
        foreach($role in $roles){$states[$role]=Act $role snapshot}
        $ok=$true
        foreach($role in $roles){
            $d=$states[$role];$v=$d.Readback.Panel;$want=if($role -eq 'Host'){$hp}else{$jp}
            if(!$v.Ready -or $v.Pending -or $v.Reserved -ne 0 -or $v.Revision -ne $rev -or $v.Available -ne $stock -or
                $d.Readback.NativePills -ne $want -or $v.Local -ne $want -or $d.Slot.Count -ne 16 -or !$v.Open -or !$v.Selected){$ok=$false}
        }
        if($ok -and $states.Host.Readback.Campaign -ceq $states.Join.Readback.Campaign){return $states}
        Start-Sleep 1
    }while([datetime]::UtcNow -lt $end)
    throw "No committed pair $hp/$jp/$stock revision $rev"
}
function SlotDigest($rows){
    if($rows.Count -ne 16 -or @($rows.File|Sort-Object -Unique).Count -ne 16){throw 'Incomplete native slot'}
    $entries=foreach($f in $rows | Sort-Object File){
        if($f.File -cnotmatch '^SaveObject\w+\.save$' -or $f.SHA256 -cnotmatch '^[A-F0-9]{64}$'){throw 'Malformed native member'}
        "$($f.File) $($f.SHA256)"
    }
    $sha=[Security.Cryptography.SHA256]::Create()
    try{[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes(($entries -join "`n")))).Replace('-','')}
    finally{$sha.Dispose()}
}
try{
    foreach($role in $roles){$workers[$role]=Worker $role;$errors[$role]=$workers[$role].StandardError.ReadToEndAsync()}
    foreach($role in $roles){$null=Act $role seed}
    foreach($role in $roles){$null=Act $role boot}
    # Load the first transfer's writer last so its checkpoint is fresh when both panels agree.
    foreach($role in 'Join','Host'){$null=Act $role load;$null=Act $role open}
    $before=Pair 2 0 0 1
    foreach($case in @(
        @{Role='Host';Op='deposit';H=1;J=0;S=1},
        @{Role='Join';Op='withdraw';H=1;J=1;S=0},
        @{Role='Join';Op='deposit';H=1;J=0;S=1},
        @{Role='Host';Op='withdraw';H=2;J=0;S=0}
    )){
        $role=$case.Role;$op=$case.Op;$stage="$role $op";$oldPID=$running[$role].PID
        $prior=$before[$role];$oldRev=$prior.Readback.Panel.Revision
        $read=Act $role $op
        if($read.Readback.Panel.Transfer -ceq 'Inventory or checkpoint changed; save and reload'){
            # Prepare raised before the controller allocated an ID. Check both authoritative views
            # and both disk preimages before allowing exactly one retry in a freshly loaded actor.
            $stable=Pair $before.Host.Readback.NativePills $before.Join.Readback.NativePills $prior.Readback.Panel.Available $oldRev
            foreach($side in $roles){
                if(Compare-Object $before[$side].Slot $stable[$side].Slot -Property File,SHA256){throw 'Cannot retry: native slot changed'}
                if(($stable[$side].Log -join "`n") -cne ($before[$side].Log -join "`n")){throw 'Cannot retry: new native or transaction evidence'}
            }
            $expectedSlot=SlotDigest $prior.Slot
            $priorLoad=@($prior.Log|Where-Object {$_ -cmatch "STASH98 LOADED process=[0-9a-f]{32} slot=$expectedSlot pills=\d+ bag=[A-F0-9]{64}"}|Select-Object -Last 1)
            if($priorLoad.Count -ne 1 -or $priorLoad[0] -cnotmatch 'bag=([A-F0-9]{64})'){throw 'Prior native load certificate missing'}
            $expectedBag=$Matches[1]
            $null=Act $role stop;$new=Act $role boot
            if($new.PID -eq $oldPID){throw 'Refusal retry requires fresh actor'}
            $oldPID=$new.PID
            $reload=Act $role load
            if($reload.Readback.NativePills -ne $prior.Readback.NativePills -or (SlotDigest $reload.Slot) -cne $expectedSlot -or
                !(($reload.Log -join "`n") -cmatch "STASH98 LOADED process=[0-9a-f]{32} slot=$expectedSlot pills=\d+ bag=$expectedBag")){
                throw 'Cannot retry: fresh actor did not load original native bag and complete checkpoint'
            }
            $read=Act $role $op
            if($read.Readback.Panel.Transfer -ceq 'Inventory or checkpoint changed; save and reload'){throw 'Fresh native preimage refused again'}
        }
        $deadline=[datetime]::UtcNow.AddSeconds(75);$id=$null
        do{
            $lines=@($read.Log|Where-Object {$_ -match 'STASH98 SAVED receipt=([0-9a-f]{32})'})
            if($lines.Count -and $lines[-1] -match 'STASH98 SAVED receipt=([0-9a-f]{32}) slot=([0-9A-F]{64})'){
                $candidateId=$Matches[1];$digest=$Matches[2]
                $persisted=($read.Log -join "`n") -cmatch "STASH98 SAVED id=$candidateId role=$role "
                if($candidateId -notin $receipts -and $persisted -and $read.Slot.Count -eq 16 -and (SlotDigest $read.Slot) -ceq $digest){
                    $id=$candidateId;break
                }
            }
            Start-Sleep 1;$read=Act $role snapshot
        }while([datetime]::UtcNow -lt $deadline)
        if(!$id){throw 'No newly saved native receipt'}
        $writer=$read
        $null=Act $role stop;$null=Act $role boot
        if($oldPID -eq $running[$role].PID){throw 'Expected a fresh process'}
        $null=Act $role load;$null=Act $role open
        $after=Pair $case.H $case.J $case.S ($oldRev+2)
        $deposit=($op -eq 'deposit').ToString()
        $final="STASH98 FINAL id=$id role=$role item=23204 quantity=1 deposit=$deposit revision=$($oldRev+2) available=$($case.S) reserved=0"
        if(!(($after.Host.Log -join "`n").Contains($final)) -or
            !(($after[$role].Log -join "`n") -match "STASH98 LOADED process=[0-9a-f]{32} slot=$digest ") -or
            (Compare-Object $writer.Slot $after[$role].Slot -Property File,SHA256) -or
            !(Compare-Object $prior.Slot $after[$role].Slot -Property File,SHA256)){throw 'Missing bound Host finalization or fresh native save proof'}
        $other=if($role -eq 'Host'){'Join'}else{'Host'}
        if(Compare-Object $before[$other].Slot $after[$other].Slot -Property File,SHA256){throw 'Other native slot changed'}
        $receipts+=$id;$summary.Transactions+=@(@{Id=$id;Operation=$stage;Host=$case.H;Join=$case.J;Available=$case.S;Revision=$oldRev+2;WriterPID=$oldPID;ReaderPID=$running[$role].PID;Slot=$digest})
        $before=$after
    }
    foreach($role in $roles){$null=Act $role close}
    $summary.Result='PASS'
}catch{$summary.Error="$stage - $($_.Exception.Message)"}
finally{
    foreach($role in $roles){
        try{if($running.ContainsKey($role)){$null=Act $role stop}}catch{$summary.Result='FAIL';$summary["Cleanup$role"]=$_.Exception.Message}
        if($workers.ContainsKey($role)){
            $p=$workers[$role]
            try{$p.StandardInput.WriteLine('quit');$p.StandardInput.Close();if(!$p.WaitForExit(60000)){throw 'Worker did not exit'}
                $errors[$role].Result|Set-Content "$out/$role-stderr.txt"
            }catch{$summary.Result='FAIL';$summary["Worker$role"]=$_.Exception.Message}finally{$p.Dispose()}
        }
    }
    $summary|ConvertTo-Json -Depth 5|Set-Content "$out/result.json" -Encoding UTF8
}
if($summary.Result -ne 'PASS'){throw "Desktop integration failed: $($summary.Error); $out"}
"PASS four native transfers $out"
