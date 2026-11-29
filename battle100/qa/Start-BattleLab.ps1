param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or (Test-Path "$r/results/events.txt")){throw 'Fresh prepared lab required'}
if(Get-Process WindowsSandboxClient,WindowsSandboxRemoteSession,vmmemWindowsSandbox -ErrorAction SilentlyContinue){throw 'Another Sandbox is running'}
$lab=Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json;$cfg=Get-Content "$r/control/npc99.json" -Raw|ConvertFrom-Json
if(Test-Path "$r/control/await-product-pilot.flag"){throw 'Expected standalone companion is still being built'}
[xml]$xml=Get-Content "$r/Dual.wsb" -Raw
if($xml.Configuration.Networking -cne 'Disable' -or $xml.Configuration.ClipboardRedirection -cne 'Disable' -or
   (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256 -or (Get-FileHash "$r/control/Guest.ps1").Hash -cne $lab.GuestSHA256 -or
   $cfg.Candidate -cne $CandidateHash -or (Get-FileHash "$r/control/npc99/HerosAdventureCoop.Diagnostics.dll").Hash -cne $CandidateHash){throw 'Guest integrity mismatch'}
Start-Process "$env:WINDIR/System32/WindowsSandbox.exe" -WindowStyle Hidden -ArgumentList ('"'+$r+'\Dual.wsb"')
$deadline=[datetime]::UtcNow.AddMinutes(10)
while(!(Test-Path "$r/results/events.txt") -or !(Select-String -LiteralPath "$r/results/events.txt" -SimpleMatch 'Join wrapper=' -Quiet)){
 if((Test-Path "$r/results/done.txt") -or [datetime]::UtcNow -gt $deadline){throw "Guest startup failed $r"}
 Start-Sleep 2
}
& "$PSScriptRoot/../../playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load
