param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Lines,[switch]$Wait)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or !(Test-Path "$r/control/recovery-lab.json") -or (Test-Path "$r/results/done.txt")){throw 'Active project lab required'}
if((Test-Path "$r/pause-core.txt") -and @(Get-PSCallStack|Where-Object {$_.ScriptName -like '*\Run-Core99.ps1'}).Count){
    throw 'Pilot paused this candidate after its completed stage; captured observations are retained.'
}
$Lines=& "$PSScriptRoot/../../battle101/qa/Resolve-DuelInput.ps1" -Run $r -Command $Lines
foreach($line in ($Lines -split ',')){
 if($line -cnotmatch '^(Host|Join) (npc99 (learn102|residents|gueststrike|hoststrike|bothstrike|settle|duel|consent|waitturn|cancelmove|volunteer|trial|hostblocked|joinrest|aftertrial|abandon|rest|auto|observe|install|state|fixture|pair|twoloadshop|twomanor|twophysician|enter_20507|enter_2250|twoshop|twotravel|restorej|loadj|manual|stashkey|savehouse|loadhouse|(?:enter|save|load)_(?:110[1345678]|20310)|talk_\d{1,6})|op92 (save|waitready)|info|shot|close|restart|end|wait \d{1,5}|key \d{1,3} \d{1,4}|click \d{1,4} \d{1,4})$'){throw "Unknown step $line"}
}
$last=Get-ChildItem "$r/commands" -File -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
if($last -and !(Test-Path "$r/results/$($last.BaseName).status")){throw "Pending command $($last.Name)"}
$tag='{0:D3}' -f (1+[int]$last.BaseName)
$stream=[IO.File]::Open("$r/commands/$tag.txt",[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$bytes=[Text.Encoding]::ASCII.GetBytes(($Lines.Replace(',', [environment]::NewLine))+[environment]::NewLine);$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
if($Wait){$end=[datetime]::UtcNow.AddMinutes(9);while(!(Test-Path "$r/results/$tag.status")){
 if((Test-Path "$r/results/done.txt") -and $Lines -match ' end$'){return $tag}
 if((Test-Path "$r/results/done.txt") -or [datetime]::UtcNow -gt $end){throw "Incomplete stage $tag"};Start-Sleep 2}
 $status=$null
 for($retry=0;$retry -lt 25 -and !$status;$retry++){
    try{$status=[IO.File]::ReadAllText("$r/results/$tag.status").Trim()}catch [IO.IOException]{}
    if(!$status){Start-Sleep -Milliseconds 180}
 }
 if($status -cne 'OK'){throw "Failed stage $tag $status"}}
$tag

