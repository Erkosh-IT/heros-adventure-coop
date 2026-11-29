param([Parameter(Mandatory)][string]$Run,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Reload)
$ErrorActionPreference='Stop'
$proof=& "$PSScriptRoot/Verify-DualPickup.ps1" -Run $Run -Before $Before -After $After
$dir=(Resolve-Path -LiteralPath "$Run/results").Path
if([int]$Reload -le [int]$After){throw 'Reload capture must follow the award'}
$reloaded=foreach($initial in $proof.Clients){
    $role=$initial.Role
    $pidBefore=$initial.Process
    $proc=Get-Content "$dir/$Reload-$role-process-*.json" -Raw|ConvertFrom-Json
    $prior=Get-Content "$dir/$After-$role-process-*.json" -Raw|ConvertFrom-Json
    if($proc.Account -cne $prior.Account -or $proc.Profile -cne $prior.Profile -or $proc.PID -eq $pidBefore -or
       $proc.Attempt -le $prior.Attempt -or [DateTimeOffset]::Parse($proc.StartedUtc) -le [DateTimeOffset]::Parse($prior.StartedUtc)){
        throw "$role lacks a new process in the same guest profile"
    }
    $log="$dir/$Reload-$role-LogOutput.log"
    $text=[IO.File]::ReadAllText($log)
    $id=if($role -eq 'Host'){0}else{1}
    $phase=if($id -eq 1 -and $initial.Winner -eq 1){'(Collected|Reserved)'}else{'Collected'}
    if($text -notmatch "PICKUP READY actor=$id map=1301 building=11 item=23204 quantity=2 phase=$phase\b" -or
       $text -match 'PICKUP GRANTED|PICKUP RESERVED|SHRINE GRANT verified=|PICKUP DISABLED|PICKUP HOLD'){
        throw "$role journal not restored cleanly, or another native grant was attempted"
    }
    $reads=@(& "$PSScriptRoot/Read-PickupEvidence.ps1" -LogFile $log|Where-Object Process -eq $proc.PID)
    if(!$reads.Count -or @($reads|Where-Object {$_.Event -ne 'state' -or !$_.HiddenItemsPicked -or $_.Count -ne $initial.After}).Count){
        throw "$role did not load the expected native inventory and picked bit before reconciliation"
    }
    $s=$reads[-1]
    [pscustomobject]@{Role=$role;InitialPID=$pidBefore;ReloadedPID=$proc.PID;Attempt=$proc.Attempt;Count=$s.Count;Picked=$s.HiddenItemsPicked;Frame=$s.Frame;Log=(Split-Path $log -Leaf)}
}
[pscustomobject]@{Result='PASS';Check='New processes loaded both native inventories and collected building before any repeated mark or grant';Case=$proof.Case;PluginSHA256=$proof.PluginSHA256;Receipt=$proof.Clients[0].Receipt;Clients=$reloaded}
