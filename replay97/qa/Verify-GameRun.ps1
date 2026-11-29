param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidateSet('Integration','Release')][string]$Tier)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$d="$r/results"
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json
$wsb=[xml][IO.File]::ReadAllText("$r/Dual.wsb")
if((Split-Path $r) -cne "$mod\build" -or (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256 -or
    $wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable' -or
    (Get-Content "$d/done.txt" -Raw).Trim() -cne 'finished'){throw 'Offline completed run required'}
$end=Get-ChildItem "$r/commands" -File -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
if((Get-Content $end.FullName -Raw).Trim() -cne 'Host end'){throw 'Unrecognized final stage'}
$evidence=@{}
foreach($role in 'Host','Join'){
    $files=@(Get-ChildItem $d -Filter "$($end.BaseName)-$role-exit-*.txt")
    if($files.Count -ne 1 -or (Get-Content $files[0].FullName -Raw) -cnotmatch '^exit=0 '){throw "Missing normal $role exit"}
    $evidence[$role]=$files[0].Name
}
$files=@(Get-ChildItem $d -File -Filter 'replay97-C-???.json')
if($files.Count -ne 1){throw 'Expected one verified C run'}
$row=Get-Content $files[0].FullName -Raw|ConvertFrom-Json
$success=& "$PSScriptRoot/Verify-Replay.ps1" -Run $r -Before $row.Before -Cut $row.Cut -Preimage $row.Preimage -Saved $row.Saved -Reload $row.Fresh -Retry $row.Retry
$result=[ordered]@{Tier=$Tier;Candidate=$lab.Candidate;Scope='Two private game processes in one offline Sandbox';C=$success;Exits=$evidence}
if($Tier -ceq 'Release'){
    $files=@(Get-ChildItem $d -File -Filter 'replay97-Mid-???.json')
    if($files.Count -ne 1){throw 'Missing partial-save hold evidence'}
    $row=Get-Content $files[0].FullName -Raw|ConvertFrom-Json
    $result['Mid']=& "$mod/withdrawal/qa/cases/Verify-Case.ps1" -Run $r -Case Mid -Before $row.Before -Cut $row.Cut -Final $row.Final -Retry $row.Retry
    $read=Get-Content "$d/qa-$($row.Final)-Join/slot-residue.json" -Raw|ConvertFrom-Json
    $again=Get-Content "$d/qa-$($row.Retry)-Join/slot-residue.json" -Raw|ConvertFrom-Json
    if($read.Canonical -ne 16 -or $again.Canonical -ne 16 -or $read.Tag -cne $row.Final -or $again.Tag -cne $row.Retry -or
        $read.Total -ne 16+@($read.Temporary).Count -or $read.Total -ne $again.Total -or
        (Compare-Object @($read.Temporary) @($again.Temporary) -Property File,Bytes,SHA256)){throw 'Torn-slot residue changed on retry'}
    $result['Mid']|Add-Member -NotePropertyName TemporaryMembersOnFreshReload -NotePropertyValue $read.Temporary
}
$result|ConvertTo-Json -Depth 6|Set-Content "$d/replay97-verified.json"
& "$PSScriptRoot/Use-FundingSeed.ps1" -Run $r -Register
Write-Output "PASS $Tier $($lab.Candidate) $d/replay97-verified.json"
