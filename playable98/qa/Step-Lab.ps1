param([Parameter(Mandatory)][string]$Run,
    [ValidateSet('load','open','close','snapshot','deposit','withdraw')][string]$HostAction,
    [ValidateSet('load','open','close','snapshot','deposit','withdraw','cut','forest','loadforest','temple','search')][string]$JoinAction,
    [ValidateSet('Host','Join','Both')][string]$Restart,[switch]$End,[ValidateSet('Host','Join')][string]$Stopped,[ValidateSet('Host','Join')][string]$StartRole,[ValidateSet('Host','Join')][string]$Walk,
    [ValidateSet('plus','close')][string]$HostClick)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$last=Get-ChildItem "$r/commands" -File -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
$tag='{0:D3}' -f (1+[int]$last.BaseName)
if((Split-Path $r) -cne "$mod\build" -or !(Test-Path "$r/control/qa98.json")){throw 'Unrecognized lab'}
$boot=Get-Content "$r/physical-boot.json" -Raw|ConvertFrom-Json
$now=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1
if($boot.BootRecord -ne $now.RecordId){throw 'Physical host restarted'}
$lines=@(
    if($End){'Host end'} else {
        if($Stopped){"$Stopped close"}
        if($StartRole){"$StartRole restart"}
        if($Walk){"$Walk click 850 490";"$Walk wait 5000"}
        if($HostClick -eq 'plus'){'Host click 644 418'}
        if($HostClick -eq 'close'){'Host click 624 196'}
        if($Restart -in 'Host','Both'){'Host close'}
        if($Restart -in 'Join','Both'){'Join close'}
        if($Restart -in 'Host','Both'){'Host restart'}
        if($Restart -in 'Join','Both'){'Join restart'}
        if($HostAction){'Host op92 waitready'}
        if($JoinAction -and !$HostAction){'Join op92 waitready'}
    })
if(!$lines.Count){throw 'Missing action'}
@{Host=if($HostAction -and $JoinAction){'parallel'}else{$HostAction};PairHost=$HostAction;Join=$JoinAction}|ConvertTo-Json|Set-Content "$r/control/actions98-$tag.json"
$sent=& "$mod/recovery/qa/Send92.ps1" -Run $r -Lines ($lines -join ',')
if($sent -cne $tag){throw 'Command queue raced'}
$until=[datetime]::UtcNow.AddMinutes(8)
while(!(Test-Path "$r/results/$tag.status")){
    if($End -and (Test-Path "$r/results/done.txt")){break}
    if((Test-Path "$r/results/done.txt") -or [datetime]::UtcNow -gt $until){throw "Failed or timed out at $tag"}
    Start-Sleep 2
}
if(!$End -and (Get-Content "$r/results/$tag.status" -Raw).Trim() -cne 'OK'){throw "Stage $tag failed: $(Get-Content "$r/results/$tag.status" -Raw)"}
$tag
