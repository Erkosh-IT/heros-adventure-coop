param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Candidate)
$ErrorActionPreference='Stop'
$q=$PSScriptRoot;$mod=(Resolve-Path "$q/../..").Path;$r=(Resolve-Path $Run).Path;$c="$r/control"
if((Split-Path $r) -ne "$mod\build" -or !(Test-Path "$c/collectible-lab.json") -or (Test-Path "$r/results/done.txt")){throw 'Expected a prepared isolated collectible lab'}
$d=[IO.Directory]::CreateDirectory("$c/candidate").FullName
$dll='HerosAdventureCoop.Diagnostics.dll';$observer='HerosAdventureCoop.QA.CollectibleObserver.dll';$race='HerosAdventureCoop.QA.ShrineRace.dll'
foreach($src in "$mod/collectibles/bin/$dll","$q/observer/bin/$observer","$q/stress/bin/$race"){
    $dest="$d/$(Split-Path $src -Leaf)"
    if(Test-Path $dest){if((Get-FileHash $dest).Hash -ne (Get-FileHash $src).Hash){throw 'Fresh stage required for differing binaries'}}
    else{Copy-Item -LiteralPath $src -Destination $dest}
}
if((Get-FileHash "$d/$dll").Hash -cne $Candidate -or [Reflection.AssemblyName]::GetAssemblyName("$d/$dll").Version -ne [version]'0.9.1.0'){throw 'Candidate identity mismatch'}
$racePin=(Get-FileHash "$d/$race").Hash
@{Candidate=$Candidate;Observer=(Get-FileHash "$d/$observer").Hash;RaceSHA256=$racePin}|ConvertTo-Json|Set-Content "$c/collectible-candidate.json"
@{Candidate=$Candidate;Map=1301;Building=11;RaceSHA256=$racePin}|ConvertTo-Json|Set-Content "$c/race-collectible.json"
@{Candidate=$Candidate;RaceSHA256=$racePin;RelaySHA256=(Get-FileHash "$q/stress/CollectibleRelay.ps1").Hash;Map=1400;Building=6;Item=27103;Quantity=1}|ConvertTo-Json|Set-Content "$c/collectible-stress.json"
foreach($f in 'Deploy-Collectible','Select-Seed','Arm-Test','Export-Receipts','Save-Collectible','Trace-Test','Snapshot91','DesktopState','Open-Checkpoint','Advance-Dialogue','Click-Observed','Cut-SavedPeer','Cut-CommittedGuest'){Copy-Item "$q/$f.ps1" $c -Force}
Copy-Item "$q/stress/CollectibleRelay.ps1" $c -Force
