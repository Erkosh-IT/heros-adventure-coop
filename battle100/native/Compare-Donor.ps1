param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Donor,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Held)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d=Get-Content "$r/results/npc99-$Donor-Join/readback.json" -Raw | ConvertFrom-Json
$h=Get-Content "$r/results/npc99-$Held-Host/readback.json" -Raw | ConvertFrom-Json
$x=$d.Battle.Personal|ConvertFrom-Json
$y=$h.Battle.LastTrial|ConvertFrom-Json
if ($d.Role -cne 'Join' -or $h.Role -cne 'Host' -or $d.PID -eq $h.PID -or $d.Candidate -cne $h.Candidate -or
    $x.Descriptor -cne $y.ExpectedDescriptor -or $h.Battle.VolunteerDescriptor -cne $x.Descriptor -or
    $y.Status -cne 'HELD_DONOR_MISMATCH' -or $x.TempleteUid -ne $y.template) {throw 'Need actual held readbacks from one consenting pair'}
$rows = foreach($group in 'Origin','Addition','Kungfu','Gear'){
    $a=$x.Properties.$group
    $b=$y.Properties.$group
    $keys=(@($a.PSObject.Properties.Name)+@($b.PSObject.Properties.Name))|Where-Object {$_}|Sort-Object -Unique
    foreach($k in $keys){
        if(($a.$k -join ',') -cne ($b.$k -join ',')){
            [pscustomobject]@{Group=$group;NativeKey=$k;DonorDecimalBits=$a.$k;FactoryDecimalBits=$b.$k}
        }
    }
}
[ordered]@{Status='VERIFIED_NATIVE_TEMPLATE_MISMATCH';Candidate=$d.Candidate;DonorTag=$Donor;HeldTag=$Held;
    DonorPID=$d.PID;HostPID=$h.PID;RoleRegistryCount=$y.Registry;RolePartySize=$y.Party;DonorDescriptor=$x.Descriptor;
    DetachedDescriptor=$y.ActualDescriptor;Donor=$x.Build|ConvertFrom-Json;Detached=$y.Actual|ConvertFrom-Json;
    ChangedNativeProperties=@($rows)}|ConvertTo-Json -Depth 8
