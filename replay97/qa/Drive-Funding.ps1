param([Parameter(Mandatory)][string]$Run,[ValidatePattern('^\d{3}$')][string]$Loaded,
    [ValidatePattern('^\d{3}$')][string]$Empty,[ValidatePattern('^\d{3}$')][string]$Pickup,[ValidatePattern('^\d{3}$')][string]$Written,[switch]$PrepareOnly)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne "$mod\build" -or (Test-Path "$r/results/deposit-native-readback.json")){throw 'Fresh funding fixture required'}
$base="$mod/deposit/qa/Drive-Deposit.ps1"
if((Get-FileHash $base).Hash -cne '9518C50488399660A2529A06707EBEEF9F878265CB90E9E76408D5C3DBAB8FF4'){throw 'Review the changed funding driver'}
# Reuse the verified real deposit through its first fresh Host commit. Later historic retries and restarts
# establish no further facts about this fixture.
$source=[IO.File]::ReadAllText($base)
$end=$source.IndexOf('$retry=Stage ',[StringComparison]::Ordinal)
if($end -lt 0){throw 'No recognized funding boundary'}
$source=$source.Substring(0,$end)
if(!$Loaded -and (Test-Path "$r/funding-seed.json")){
    $a=$source.IndexOf('$start=if(')
    $b=$source.IndexOf('$before=Pair $loaded 2 1')
    $entry=@'
$loaded=Stage "Host op92 menus,Join op92 menus,Host wait 3500,$snap"
$fixture=Get-Content "$r/control/test-slots/manifest.json" -Raw|ConvertFrom-Json
foreach($role in 'Host','Join'){
    $expected=@($fixture.Members|Where-Object Role -ceq $role)
    $actual=Get-Content "$out/qa-$loaded-$role/slot.json" -Raw|ConvertFrom-Json
    if($expected.Count -ne 16 -or (Compare-Object $actual $expected -Property File,Bytes,SHA256)){throw 'Freshly loaded native seed differs'}
}
'@
    $source=$source.Remove($a,$b-$a).Insert($a,$entry+[Environment]::NewLine)
}
if($Loaded){
    if(!$Empty -or !$Pickup -or !$Written -or !([int]$Empty -lt [int]$Pickup -and [int]$Pickup -lt [int]$Written -and [int]$Written -lt [int]$Loaded)){throw 'Four ordered funding stages required'}
    foreach($tag in $Empty,$Pickup,$Written,$Loaded){
        $deadline=[datetime]::UtcNow.AddMinutes(12)
        while(!(Test-Path "$r/results/$tag.status")){
            if((Test-Path "$r/results/done.txt") -or [datetime]::UtcNow -gt $deadline){throw "Missing funding stage $tag"}
            Start-Sleep 2
        }
        if((Get-Content "$r/results/$tag.status" -Raw).Trim() -cne 'OK'){throw "Failed funding stage $tag"}
    }
    $last=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
    if($last.BaseName -cne $Loaded){throw 'Funding queue has advanced'}
    $a=$source.IndexOf('$queued=@(')
    $b=$source.IndexOf('$boot=Get-Content')
    $source=$source.Remove($a,$b-$a)
    $a=$source.IndexOf('$start=if(')
    $b=$source.IndexOf('$consumed=foreach')
    $assignments='$empty="{0}"; $first="{1}"; $written="{2}"; $loaded="{3}"' -f $Empty,$Pickup,$Written,$Loaded
    $source=$source.Remove($a,$b-$a).Insert($a,$assignments+[Environment]::NewLine)
}
$source+=@'
@{Candidate=$lab.Candidate;Campaign=(Get-Content "$r/control/campaign.txt" -Raw).Trim();Transaction=$id;Empty=$empty;Preimage=$loaded;
Saved=$saved;Committed=$committed;HostRestart=$committed;HostPills=1;JoinPills=0;StashPills=1;Revision=2;Purpose='Native funding fixture'}|
ConvertTo-Json|Set-Content "$out/deposit-native-readback.json"
'@
$temp="$r/Drive-ThroughFunding.ps1"
[IO.File]::WriteAllText($temp,$source,[Text.UTF8Encoding]::new($true))
if($PrepareOnly){return $temp}
& $temp -Run $r
