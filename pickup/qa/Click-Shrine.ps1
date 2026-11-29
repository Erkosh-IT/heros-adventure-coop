param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag,
    [Parameter(Mandatory)][ValidateSet('Collect','Repeat')][string]$Action)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path $Run).Path
$pre=Get-Content "$dir/pickup-dual-preflight.json" -Raw|ConvertFrom-Json
if(!$pre.SharedPickup -or $pre.SharedDoor -or $pre.ObservedMap -ne 1301 -or $pre.Building -ne 11 -or $pre.Item -ne 23204){throw 'Wrong fixture'}
$clicks=@{}
foreach($role in 'Host','Join'){
    $log=Get-Content "$dir/results/$Tag-$role-LogOutput.log"
    $line=$log|Where-Object {$_ -cmatch 'SHRINE QA state '}|Select-Object -Last 1
    if($line -cnotmatch ' map=1301 grid=.+ item=23204 count=(\d+) story=False control=True building=11 name=xianglu1_2_2 exact=True picked=(True|False) .+ topLeft=\((\d+),(\d+)\) dimensions=1518x814'){throw "Missing controllable native shrine in $Tag-$role"}
    $count=[int]$Matches[1];$picked=$Matches[2];$x=[int]$Matches[3];$y=[int]$Matches[4]
    if($x -lt 70 -or $x -gt 1430 -or $y -lt 150 -or $y -gt 730){throw "Projected object outside safe roaming area: $x,$y"}
    if($Action -eq 'Collect' -and ($count -ne 0 -or $picked -cne 'False')){throw "Expected untouched $role"}
    if($Action -eq 'Repeat' -and $picked -cne 'True'){throw "Expected consumed $role"}
    $clicks[$role]="$role click $x $y"
}
$actions=@(if($Action -eq 'Repeat' -or $pre.Case -eq 'Simultaneous'){$clicks.Host;$clicks.Join}
    elseif($pre.Case -eq 'HostFirst'){$clicks.Host}elseif($pre.Case -eq 'JoinFirst'){$clicks.Join}else{throw 'Unknown test case'})
$actions+=@('Host wait 5500','Host info','Join info','Host shot','Join shot')
& "$PSScriptRoot/Send-Shrine.ps1" -Run $dir -Actions $actions
