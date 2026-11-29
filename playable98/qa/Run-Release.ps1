param([Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,[string]$Run,[ValidatePattern('^\d{3}$')][string]$WalkStage)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if(!$Run){
    $others=@(Get-Process WindowsSandboxClient,WindowsSandboxRemoteSession,WindowsSandbox,vmmemWindowsSandbox -ErrorAction SilentlyContinue)
    if($others.Count){throw 'Separate Windows Sandbox active; provide its requested lab or wait'}
    $Run=& "$PSScriptRoot/Prepare-Lab.ps1"
    $null=& "$PSScriptRoot/Stage-Lab.ps1" -Run $Run -Candidate "$PSScriptRoot/../bin/HerosAdventureCoop.Diagnostics.dll" -ExpectedSHA256 $CandidateHash
}
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne "$mod\build" -or (Get-Content "$r/control/qa98.json" -Raw|ConvertFrom-Json).Candidate -cne $CandidateHash -or !(Test-Path "$r/funding-seed.json")){throw 'Unknown release lab'}
[xml]$w=Get-Content "$r/Dual.wsb" -Raw
if($w.Configuration.Networking -cne 'Disable' -or $w.Configuration.ClipboardRedirection -cne 'Disable' -or (Get-FileHash "$r/Dual.wsb").Hash -cne (Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json).WSBSHA256){throw 'Unexpected isolation'}
$dir="$r/results";$step="$PSScriptRoot/Step-Lab.ps1"
if(Test-Path "$dir/done.txt"){throw 'Need live guest for release'}
$started=$false
try{
 if(!(Test-Path "$dir/events.txt")){
   if(Get-Process WindowsSandboxClient,WindowsSandboxRemoteSession,WindowsSandbox,vmmemWindowsSandbox -ErrorAction SilentlyContinue){throw 'An unrelated Sandbox is running'}
   $p=Start-Process "$env:WINDIR/System32/WindowsSandbox.exe" -WindowStyle Hidden -ArgumentList ('"'+$r+'\Dual.wsb"') -PassThru
   $until=[DateTime]::UtcNow.AddMinutes(10)
   while(!(Test-Path "$dir/events.txt") -or !(Select-String -Path "$dir/events.txt" -Pattern 'Join wrapper=' -Quiet)){
       if([DateTime]::UtcNow -gt $until){throw 'Sandbox initialization timed out'};Start-Sleep 2
   }
   $started=$true
 }
 if(!(Test-Path "$dir/sequence98-verdict.json")){
     if(Test-Path "$dir/sequence98-index.json"){throw 'Existing partial sequence. Review original evidence before driving again'}
     & "$PSScriptRoot/Run-Sequence.ps1" -Run $r -CandidateHash $CandidateHash
 }else{& "$PSScriptRoot/Verify-Sequence.ps1" -Run $r -CandidateHash $CandidateHash}
 if(Test-Path "$dir/cut98-verdict.json"){
    $old=Get-Content "$dir/cut98-verdict.json" -Raw|ConvertFrom-Json
    if($old.Status -cne 'PASS' -or $old.Candidate -cne $CandidateHash){throw 'Review original interrupted trial before resuming'}
 }else{& "$PSScriptRoot/Run-Interrupt.ps1" -Run $r -CandidateHash $CandidateHash}
 $walk=if($WalkStage){$WalkStage}else{& $step -Run $r -Walk Join -HostAction open -JoinAction open}
 $case=Get-Content "$dir/cut98-verdict.json" -Raw|ConvertFrom-Json
 $motion=& "$PSScriptRoot/Verify-Walk98.ps1" -Run $r -Before $case.Final -After $walk
 $motion|ConvertTo-Json|Set-Content "$dir/motion98.json"
 & "$PSScriptRoot/Run-MapLoot.ps1" -Run $r -CandidateHash $CandidateHash -Walk $walk
 $null=& $step -Run $r -End
 if((Get-Content "$dir/done.txt" -Raw).Trim() -cne 'finished' -or !(Select-String -Path "$dir/events.txt" -Pattern 'Host WM_CLOSE exit=0' -Quiet) -or !(Select-String -Path "$dir/events.txt" -Pattern 'Join WM_CLOSE exit=0' -Quiet)){throw 'Normal cleanup missing'}
 $releaseView=@{Status='CAPTURED';Candidate=$CandidateHash;Sequence='sequence98-verdict.json';Interruption='cut98-verdict.json';Movement=$walk}
 $releaseView|ConvertTo-Json|Set-Content "$dir/release98-verdict.json"
 try{& "$PSScriptRoot/Verify-Release.ps1" -Run $r -CandidateHash $CandidateHash}
 catch{$releaseView.Status='FAIL';$releaseView.Error=$_.Exception.Message;$releaseView|ConvertTo-Json|Set-Content "$dir/release98-verdict.json";throw}
 $releaseView.Status='PASS';$releaseView|ConvertTo-Json|Set-Content "$dir/release98-verdict.json"
}finally{
 if($started -and !(Test-Path "$dir/done.txt")){
  $last=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
  if(!$last -or (Test-Path "$dir/$($last.BaseName).status")){$null=& $step -Run $r -End}
 }
}
