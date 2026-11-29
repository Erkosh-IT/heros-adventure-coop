param([string]$OutputDirectory,
    [ValidatePattern('^[A-F0-9]{64}$')][string]$CoreHash,
    [ValidatePattern('^[A-F0-9]{64}$')][string]$CoreManifestHash,
    [string]$CoreDirectory)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$project=Split-Path $mod
$game="$project/test-install"
if([bool]$CoreHash -ne [bool]$CoreManifestHash){throw 'Specify both the core DLL and manifest pins'}
if(!$CoreHash){
    $CoreHash='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
    $CoreManifestHash='9458A0D589C9305C631A473ACAD838992F3BDA4035102F5FA94BE188142BFBEE'
}
function HashFile($path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function Pin($path,$expected) { if((HashFile $path) -cne $expected){throw "Input differs: $path"} }
if(!$CoreDirectory){
    $CoreDirectory="$mod/battle100/bin"
    if(!(Test-Path "$CoreDirectory/build.json") -or (HashFile "$CoreDirectory/build.json") -cne $CoreManifestHash){
        $CoreDirectory="$mod/build/battle-0.10.0-$($CoreHash.Substring(0,8).ToLowerInvariant())"
    }
}
Pin "$CoreDirectory/build.json" $CoreManifestHash
Pin "$CoreDirectory/HerosAdventureCoop.Diagnostics.dll" $CoreHash
$core=Get-Content -LiteralPath "$CoreDirectory/build.json" -Raw|ConvertFrom-Json
if($core.SHA256 -cne $CoreHash){throw 'Pinned manifest and core are not a pair'}
$sdk="$env:ProgramFiles/dotnet/sdk/10.0.404/Roslyn/bincore"
foreach($pin in $core.Compiler){$name,$hash=$pin -split ' ',2; Pin "$sdk/$name" $hash}
$references=@($core.References)+@('Mono.Cecil.dll 769A59793D4B8885BBBFBC5AEE8F57A0D4E34D275C56C60C03994309B87F67E9')
$refs=@(foreach($pin in $references){
    $name,$hash=$pin -split ' ',2
    $resolved=@("$game/dotnet/$name","$game/BepInEx/core/$name","$project/offline-inspector/interop/$name")|
        Where-Object{ (Test-Path -LiteralPath $_ -PathType Leaf) -and (HashFile $_) -ceq $hash }|Select-Object -First 1
    if(!$resolved){throw "Missing exact compiler reference $name"}
    "/reference:$resolved"
})
$inputs=@('net/UdpWire.cs','withdrawal/WithdrawalWire.cs','battle100/native/GuestCombatDescriptor.cs','battle100/runtime/WildEncounter.cs','battle100/runtime/WildLoadout.cs','battle100/loadout/WildLoadoutCapture.cs',
    'battle104/native/GuestStarterLoadout.cs','battle104/native/NormalEncounterBridge.cs','battle104/native/MirrorBattleState.cs','battle104/native/MirrorRewardSync.cs','battle104/native/MirrorBattleController.cs','battle104/native/NativeSummonTrial.cs','battle104/native/StarterProjection.cs',
    'battle102/actions/NativeDefenceWitness.cs','battle103/actions/NativeDefenceGate.cs','battle104/actions/DefenceChannel.cs',
    'battle104/native/LearnedDonor.cs','battle104/native/NativeCombatChoice.cs','battle101/companion/CandidateEncounter.cs','battle104/companion/TrainingBattlePilot.cs','battle104/companion/Build.ps1')
$inputs+='battle101/ui/JoinBattlePanel.cs'
$ui=@(Get-ChildItem "$mod/battle103/ui/*.cs" -File | Sort-Object Name)
if(!$ui){throw 'No Join panel source'}
$inputs+=@($ui|ForEach-Object {"battle103/ui/"+$_.Name})
if(!$OutputDirectory){$OutputDirectory="$PSScriptRoot/bin"}
$out=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sourceRoot=[IO.Directory]::CreateDirectory("$out/inputs").FullName
$sources=@(foreach($file in $inputs){
    # Preserve the exact bytes supplied to csc even if a separate maintainer updates the live source mid-build.
    $bytes=[IO.File]::ReadAllBytes("$mod/$file")
    $h=[Security.Cryptography.SHA256]::Create()
    try{$digest=[BitConverter]::ToString($h.ComputeHash($bytes)).Replace('-','')}finally{$h.Dispose()}
    $saved="$sourceRoot/$digest/$file"
    if(Test-Path -LiteralPath $saved){Pin $saved $digest}else{
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved))
        [IO.File]::WriteAllBytes($saved,$bytes)
    }
    [ordered]@{File=$file;SHA256=$digest}
})
foreach($s in $sources){
    $shared=@($core.Sources|Where-Object File -ceq $s.File)
    if($shared.Count -gt 1 -or $shared.Count -eq 1 -and $shared[0].SHA256 -cne $s.SHA256){
        throw "Shared code does not match the compiled core: $($s.File)"
    }
}
$generated="$out/CoreIdentity.g.cs"
[IO.File]::WriteAllText($generated,"namespace HerosAdventureCoop { internal static class PilotBuild { internal const string CoreHash = `"$coreHash`"; } }",[Text.UTF8Encoding]::new($false))
$dll="$out/HerosAdventureCoop.BattlePilot.dll"
$argsList=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/pathmap:$out=/_/pilot","/out:$dll")+$refs+
    @($sources|Where-Object {$_.File.EndsWith('.cs')}|ForEach-Object {"$sourceRoot/$($_.SHA256)/$($_.File)"})+@($generated)
& dotnet "$sdk/csc.dll" @argsList
if($LASTEXITCODE){throw 'Companion compilation failed'}
$sha=HashFile $dll
$manifest=[ordered]@{Version='0.10.7';Core=$CoreHash;CoreManifest=$CoreManifestHash;SHA256=$sha;Sources=$sources;
    GeneratedSource=HashFile $generated;References=$references;Compiler=$core.Compiler}
$manifest | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 -LiteralPath "$out/build.json"
Write-Output "Compiled Host/Join battle pilot $sha"
