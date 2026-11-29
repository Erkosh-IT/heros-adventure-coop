param([Parameter(Mandatory)][string]$Run,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
      [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After)
$ErrorActionPreference='Stop'
$runDir=(Resolve-Path -LiteralPath $Run).Path
$preflight=Get-Content -LiteralPath "$runDir/pickup-dual-preflight.json" -Raw | ConvertFrom-Json
$dll="$runDir/release/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $dll).Hash -cne $preflight.PluginSHA256 -or !$preflight.SharedPickup -or $preflight.SharedDoor){throw 'Unexpected staged release'}
$effectivePin=$preflight.PluginSHA256
$receipts=@(Get-ChildItem "$runDir/results" -File -Filter 'pickup-update-*.json')
if($receipts.Count -gt 1){throw 'Ambiguous guest update history'}
if($receipts.Count){
    $updates=Get-Content -LiteralPath $receipts[0].FullName -Raw|ConvertFrom-Json
    $effectivePin=$receipts[0].BaseName.Substring('pickup-update-'.Length)
    if($updates.Count -ne 2 -or $effectivePin -cnotmatch '^[0-9A-F]{64}$' -or
       (Get-FileHash "$runDir/control/pickup-update/$effectivePin/HerosAdventureCoop.Diagnostics.dll").Hash -cne $effectivePin){throw 'Unverified guest update payload'}
}
if([int]$After -le [int]$Before){throw 'Expected ordered capture tags'}
$rows=@()
foreach($role in 'Host','Join'){
    $beforeLog="$runDir/results/$Before-$role-LogOutput.log"
    $afterLog="$runDir/results/$After-$role-LogOutput.log"
    $beforeText=[IO.File]::ReadAllText($beforeLog)
    $afterText=[IO.File]::ReadAllText($afterLog)
    $id=if($role -eq 'Host'){0}else{1}
    if($beforeText -notmatch "PICKUP READY actor=$id map=1301 building=11 item=23204 quantity=2 phase=Free" -or
       $afterText -match 'PICKUP DISABLED|SHRINE GRANT verified=False|SHRINE REPLICA verified=False'){throw "$role failed readiness or application"}
    $start=@(& "$PSScriptRoot/Read-PickupEvidence.ps1" -LogFile $beforeLog)
    $reads=@(& "$PSScriptRoot/Read-PickupEvidence.ps1" -LogFile $afterLog)
    if(!$start.Count -or @($start|Where-Object {$_.HiddenItemsPicked -or $_.Event -ne 'state' -or $_.Count -ne $preflight.UntouchedNativeCount}).Count){throw "$role missing untouched native evidence"}
    $pidRole=$start[-1].Process
    $instance=Get-Content "$runDir/results/$After-$role-process-*.json" -Raw|ConvertFrom-Json
    if($instance.PID -ne $pidRole -or $instance.Account -cne "Hero$role"){throw "$role process identity mismatch"}
    if($receipts.Count){
        $u=@($updates|Where-Object Role -ceq $role)
        if($u.Count -ne 1 -or $u[0].Next -cne $effectivePin -or $u[0].Old -cne $preflight.PluginSHA256 -or
           $u[0].StoppedPID -eq $pidRole -or $u[0].Destination -cne "C:\HeroDual\$role\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll" -or
           $receipts[0].LastWriteTimeUtc -gt [DateTimeOffset]::Parse($instance.StartedUtc).UtcDateTime){throw "$role did not launch with the updated binary"}
    }
    $reads=@($reads|Where-Object Process -eq $pidRole)
    $opening=@($reads|Where-Object Event -eq 'before-mark')
    $closing=@($reads|Where-Object Event -eq 'after-mark')
    $final=@($reads|Where-Object Event -eq 'state')[-1]
    if($opening.Count -ne 1 -or $closing.Count -ne 1 -or $opening[0].Frame -ne $closing[0].Frame -or
       $opening[0].HiddenItemsPicked -or !$closing[0].HiddenItemsPicked -or !$final.HiddenItemsPicked -or
       $opening[0].Count -ne $final.Count -or $closing[0].Count -ne $final.Count){throw "$role native boundary or inventory mismatch"}
    $proof=[regex]::Matches($afterText,'PICKUP (?:GRANTED winner=(?<winner>[01])|EMPTY actor=[01] winner=(?<winner>[01])) receipt=(?<receipt>[1-9]\d*) before=(?<from>\d+) after=(?<to>\d+) picked=True')
    if($proof.Count -ne 1){throw "$role expected exactly one verified journal application"}
    $winner=[int]$proof[0].Groups['winner'].Value
    $delta=if($winner -eq $id){2}else{0}
    $receipt=$proof[0].Groups['receipt'].Value
    if($proof[0].Groups['from'].Value -ne [string]$start[-1].Count -or $proof[0].Groups['to'].Value -ne [string]$final.Count -or
       $final.Count -ne $start[-1].Count+$delta){throw "$role unexpected inventory delta"}
    if($role -eq 'Host' -and ($afterText -notmatch "PICKUP COMMITTED winner=$winner receipt=$receipt\b" -or
       $afterText -notmatch "PICKUP RESERVED winner=$winner request=\d+ receipt=$receipt\b")){throw 'Missing matching host reservation/commit'}
    $rows+=[pscustomobject]@{Role=$role;Process=$pidRole;Winner=$winner;Receipt=$receipt;Before=$start[-1].Count;After=$final.Count;Picked=$final.HiddenItemsPicked;NativeMarkFrame=$closing[0].Frame;Capture=$After}
}
if($rows[0].Receipt -ne $rows[1].Receipt -or $rows[0].Winner -ne $rows[1].Winner -or $rows[0].Process -eq $rows[1].Process){throw 'Cross-client receipts or processes mismatch'}
if(($preflight.Case -eq 'HostFirst' -and $rows[0].Winner -ne 0) -or ($preflight.Case -eq 'JoinFirst' -and $rows[0].Winner -ne 1)){throw 'Unexpected winner for this test'}
[pscustomobject]@{Result='PASS';Case=$preflight.Case;Check='Two native counts and building flags, one host receipt';PluginSHA256=$effectivePin;Clients=$rows}
