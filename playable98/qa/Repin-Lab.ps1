param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,[Parameter(Mandatory)][string]$ExpectedSHA256)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne "$mod\build" -or !(Test-Path "$r/control/qa98.json") -or (Test-Path "$r/results/done.txt")){throw 'Expected live private lab'}
$c="$r/control"
$cfg=Get-Content "$c/qa98.json" -Raw|ConvertFrom-Json
$new=(Get-FileHash $Candidate).Hash
if($new -cne $ExpectedSHA256 -or $new -ceq $cfg.Candidate -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $Candidate)).Version -ne [version]'0.9.8.0'){throw 'Unexpected replacement'}
$next=[IO.Directory]::CreateDirectory("$c/repin-$new").FullName
Copy-Item $Candidate "$next/HerosAdventureCoop.Diagnostics.dll" -Force
Copy-Item "$PSScriptRoot/Guest-Action98.ps1" "$c/Guest-Action98.ps1" -Force
$last=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
$tag='{0:D3}' -f (1+[int]$last.BaseName)
Copy-Item "$PSScriptRoot/bin/HerosAdventureCoop.QA.StashCut.dll" "$next/HerosAdventureCoop.QA.StashCut.dll" -Force
@{Host='upgrade';Previous=$cfg.Candidate;Next=$new}|ConvertTo-Json|Set-Content "$c/actions98-$tag.json"
$cmd='Host close,Join close,Host op92 waitready'
if((-join (Get-Content $last.FullName)) -eq 'Host closeJoin close' -and (Get-Content "$r/results/$($last.BaseName).status" -Raw).Trim() -eq 'OK'){$cmd='Host op92 waitready'}
$sent=& "$mod/recovery/qa/Send92.ps1" -Run $r -Lines $cmd
if($tag -ne $sent){throw 'Concurrent driver'}
$until=[datetime]::UtcNow.AddMinutes(3)
while(!(Test-Path "$r/results/$tag.status")){
    if((Test-Path "$r/results/done.txt") -or [datetime]::UtcNow -gt $until){throw 'Incomplete stopped update'}
    Start-Sleep -Seconds 1
}
if((Get-Content "$r/results/$tag.status" -Raw).Trim() -cne 'OK'){throw "Update stage $tag failed"}
$cfg.Candidate=$new;$cfg|ConvertTo-Json|Set-Content "$c/qa98.json"
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
$lab.Candidate=$new;$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json"
& "$mod/recovery/qa/Send92.ps1" -Run $r -Lines 'Host restart,Join restart'
