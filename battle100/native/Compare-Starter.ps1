param([Parameter(Mandatory)][string]$DonorReadback,[Parameter(Mandatory)][string]$HostReadback)
$ErrorActionPreference='Stop'
$d=Get-Content -Raw $DonorReadback | ConvertFrom-Json
$h=Get-Content -Raw $HostReadback | ConvertFrom-Json
if($d.Role -cne 'Join' -or $h.Role -cne 'Host' -or $d.Candidate -cne $h.Candidate -or $d.PID -eq $h.PID){throw 'Need independent readbacks on the same candidate'}
$donor=$d.Battle.Personal|ConvertFrom-Json
$trial=$h.Battle.LastTrial|ConvertFrom-Json
if($trial.template -ne 100401 -or [string]::IsNullOrEmpty($donor.Starter) -or $donor.Starter -cnotmatch '^S1\.' -or
    $h.Battle.VolunteerDescriptor -cne $donor.Descriptor){throw 'Missing authentic starter pairing'}
if($trial.Status -ceq 'ATTACHED_BOUNDED_MATCH'){
    if($trial.Matched -cne $donor.Starter -or $trial.NativeHp -ne $donor.CurHp -or $trial.NativeEp -ne $donor.CurEp){throw 'Attached starter readback differs'}
    [ordered]@{Scope='S1 and resources only';Status='MATCH';Candidate=$h.Candidate;JoinPID=$d.PID;HostPID=$h.PID;NativeHp=$trial.NativeHp;NativeEp=$trial.NativeEp}|ConvertTo-Json
    return
}
if($trial.Status -cne 'HELD_STARTER_MISMATCH' -or $trial.ExpectedStarter -cne $donor.Starter){throw 'Missing genuine native hold evidence'}
$actual=$trial.Actual|ConvertFrom-Json
$brief=$donor.Build|ConvertFrom-Json
$changes=@(foreach($name in $brief.PSObject.Properties.Name){if(($actual.$name -join ',') -cne ($brief.$name -join ',')){[pscustomobject]@{Category='Actor';Field=$name;Join=$brief.$name;Detached=$actual.$name}}}
foreach($group in 'Origin','Addition','Kungfu','Gear'){
    $a=$donor.Properties.$group; $b=$trial.Properties.$group
    foreach($name in ((@($a.PSObject.Properties.Name)+@($b.PSObject.Properties.Name))|Where-Object {$_}|Sort-Object -Unique)){
        if(($a.$name -join ',') -cne ($b.$name -join ',')){
            [pscustomobject]@{Category=$group;Field=$name;Join=$a.$name;Detached=$b.$name}
        }
    }
}
foreach($name in 'Traits','Effective'){if(($donor.$name -join ',') -cne ($trial.$name -join ',')){
    [pscustomobject]@{Category='Combat';Field=$name;Join=$donor.$name;Detached=$trial.$name}
}})
[ordered]@{Status=$trial.Status;Candidate=$h.Candidate;JoinPID=$d.PID;HostPID=$h.PID;Changes=$changes}|ConvertTo-Json -Depth 7
