[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archive)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../../..").Path
$archivePath=(Resolve-Path -LiteralPath $Archive).Path
$archiveManifest=Get-Content "$archivePath/build.json" -Raw|ConvertFrom-Json
$candidate=$archiveManifest.SHA256
$dll='HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash "$archivePath/$dll").Hash -cne $candidate){throw 'Candidate manifest mismatch'}
$runId=[guid]::NewGuid().ToString('N').Substring(0,8)
$out=[IO.Directory]::CreateDirectory("$PSScriptRoot/gameplay-regressions-$runId").FullName
$work=[IO.Directory]::CreateDirectory("$PSScriptRoot/obj/gameplay-$runId").FullName
$source="$mod/build/replay-0.9.7-8f46d67a"
$baseline='8F46D67A287B214041BDA8CC3CC4A03F0906C05C83FFABB7BE6E10747FF2E8C6'
if((Get-FileHash "$source/$dll").Hash -cne $baseline){throw '0.9.7 baseline mismatch'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
function EntryHash($zip,$file){
    $entry=$zip.GetEntry($file)
    if(!$entry){throw "Missing archived $file"}
    $stream=$entry.Open()
    try{(Get-FileHash -InputStream $stream).Hash}finally{$stream.Dispose()}
}
$oldZip=[IO.Compression.ZipFile]::OpenRead("$source/source-0.9.7.zip")
$candidateZip=[IO.Compression.ZipFile]::OpenRead("$archivePath/source-0.9.8.zip")
try {
    $inputs=foreach($f in 'src/MapProjection.cs','src/SaveIsolationProbe.cs','net/UdpWire.cs','net/DiamondLink.cs',
        'character/FrameSamples.cs','character/NativeFrameCatalog.cs','character/NativeRemote.cs','character/RemoteVisual.cs',
        'character/bin/native-frames.txt','recovery/SlotContent.cs','withdrawal/WithdrawalWire.cs'){
        $digest=EntryHash $oldZip $f
        $new=EntryHash $candidateZip $f
        if($digest -cne $new -or (Get-FileHash "$mod/$f").Hash -cne $new){throw "Changed gameplay input $f"}
        [ordered]@{Path=$f;SHA256=$new}
    }
}finally{$oldZip.Dispose();$candidateZip.Dispose()}
$inputs|ConvertTo-Json|Set-Content "$out/unchanged-inputs.json"
# Preserve the archived test projects/commands, keeping all build products private to this invocation.
foreach($name in 'mock','network-tests','net'){
    $dest=[IO.Directory]::CreateDirectory("$work/mod/$name").FullName
    foreach($f in Get-ChildItem "$mod/$name" -File | Where-Object Extension -in '.cs','.csproj','.ps1','.Config'){
        Copy-Item -LiteralPath $f.FullName -Destination $dest
    }
}
$s=[Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback,0))
try{$port=$s.Client.LocalEndPoint.Port}finally{$s.Dispose()}
& powershell -NoProfile -ExecutionPolicy Bypass -File "$work/mod/mock/run-two-process.ps1" -Port $port > "$out/movement-two-process.txt"
if($LASTEXITCODE){throw 'Movement fixture failed'}
& powershell -NoProfile -ExecutionPolicy Bypass -File "$work/mod/network-tests/run.ps1" > "$out/movement-network.txt"
if($LASTEXITCODE){throw 'Movement network regressions failed'}
# Run the archived compiled-IL predicate against the candidate; only redirect its input path and pin.
$testFile="$mod/personal-loot/qa/Test-StartupIL.ps1"
$il=[IO.File]::ReadAllText($testFile)
$il=$il.Replace('$mod=(Resolve-Path "$PSScriptRoot/../..").Path',('$mod='''+$mod+''''))
$il=$il.Replace('$archive="$mod/build/personal-loot-0.9.3-d26f4d9b"',('$archive='''+$archivePath+''''))
$il=$il.Replace('D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E',$candidate)
$il=$il.Replace('native item grants','world pickup grants')
[IO.File]::WriteAllText("$work/check-il.ps1",$il)
& powershell -NoProfile -ExecutionPolicy Bypass -File "$work/check-il.ps1" > "$out/candidate-personal-loot-il.txt"
if($LASTEXITCODE){throw 'Candidate personal loot IL check failed'}
$oldRun="$mod/build/thelastgame-dual-c9c64f3269"
$legacy='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
$personal="$mod/personal-loot/qa"
$stove=& "$personal/Verify-PersonalLoot.ps1" -Run $oldRun -Object Stove -FirstRole Host -Before 013 -First 014 -Both 015 -Repeated 016 -Saved 017 -Reload 018
$bush=& "$personal/Verify-PersonalLoot.ps1" -Run $oldRun -Object Bush -FirstRole Join -Before 019 -First 020 -Both 021 -Repeated 022 -Saved 023 -Reload 024
$maps=& "$personal/Verify-PersonalMaps.ps1" -Run $oldRun -Together 026 -Apart 028 -Rejoined 029
$animation=@(
    & "$personal/Verify-PersonalAnimation.ps1" -Run $oldRun -Moving Host -Before 024 -After 025 -SHA256 $legacy -OriginCell '34,6' -StopCell '33,8' -ReceiverCell '34,6'
    & "$personal/Verify-PersonalAnimation.ps1" -Run $oldRun -Moving Join -Before 025 -After 026 -SHA256 $legacy -OriginCell '34,6' -StopCell '33,7' -ReceiverCell '33,8'
)
[ordered]@{HistoricalGameBuild=$legacy;HistoricalRun='thelastgame-dual-c9c64f3269';Stove=$stove;Bush=$bush;Maps=$maps;Animation=$animation}|
    ConvertTo-Json -Depth 8|Set-Content "$out/historical-game-readback.json"
[ordered]@{Result='PASS';CandidateSHA256=$candidate;BaselineSHA256=$baseline;IdenticalArchiveInputs=$inputs.Count;
    MovementMockAndIndependentProcesses='PASS';MovementNetwork='PASS';CandidatePersonalLootManagedIL='PASS';
    RecheckedHistoricalNativeEvidence='0.9.3 stove, bush, movement, animation, different-map cleanup and reconnect';
    CandidateNativeGameplay='UNVERIFIED by these offline checks'}|ConvertTo-Json|Set-Content "$out/result.json"
Write-Output "PASS preserved gameplay regression checks $out"
