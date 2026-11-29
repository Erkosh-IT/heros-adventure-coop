$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$project=Split-Path $mod
$game=Join-Path $project 'test-install'
$wrappers=Join-Path $project 'offline-inspector/interop'
$identity=Get-Content (Join-Path $project 'identity.json') -Raw|ConvertFrom-Json
foreach($pin in $identity.Hashes){
    if((Get-FileHash -LiteralPath (Join-Path $game $pin.File)).Hash -ne $pin.SHA256){throw "Wrong build: $($pin.File)"}
}
if((Get-FileHash -LiteralPath "$game/Wulin_Data/Plugins/x86_64/steam_api64.dll").Hash -ne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Expected primary GSE build'}
$baseline=Join-Path $mod 'build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash -LiteralPath $baseline).Hash -ne '6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'){throw 'Baseline fingerprint changed'}
$prior=Join-Path $mod 'build/pickup-0.9.0-2bf42e63/HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash $prior).Hash -ne '2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'){throw 'Verified 0.9.0 pickup binary fingerprint changed'}
$previous=Join-Path $mod 'build/collectibles-0.9.1-6bf44320'
$manifest=Get-Content -LiteralPath "$previous/build.json" -Raw | ConvertFrom-Json
if($manifest.SHA256 -cne '6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350' -or
    (Get-FileHash "$previous/HerosAdventureCoop.Diagnostics.dll").Hash -cne $manifest.SHA256){throw 'Verified 0.9.1 fingerprint changed'}
foreach($entry in $manifest.Sources){
    if((Get-FileHash (Join-Path $mod $entry.File)).Hash -cne $entry.SHA256){throw "Archived source changed: $($entry.File)"}
}
$sdk=Join-Path $env:ProgramFiles 'dotnet'
$compiler=Join-Path $sdk 'sdk/10.0.404/Roslyn/bincore/csc.dll'
$refs=@(foreach($f in Get-ChildItem "$game/dotnet" -Filter '*.dll'){
    try{[void][Reflection.AssemblyName]::GetAssemblyName($f.FullName);$f.FullName}catch [BadImageFormatException]{}
})
foreach($f in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','0Harmony'){
    $refs+=(Resolve-Path "$game/BepInEx/core/$f.dll").Path
}
foreach($f in 'Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.UIModule','UnityEngine.TextRenderingModule','UnityEngine.UI','UnityEngine.InputLegacyModule','UnityEngine.ScreenCaptureModule','UnityEngine.AnimationModule','ModShare.Runtime','Il2CppSystem.Core','Il2Cppmscorlib','GamePlugins.InspectorEnhance.Runtime','XNode'){
    $refs+=(Resolve-Path "$wrappers/$f.dll").Path
}
$bin=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$dll=Join-Path $bin 'HerosAdventureCoop.Diagnostics.dll'
$sources=@("$mod/src/MapProjection.cs","$mod/src/SaveIsolationProbe.cs","$mod/net/UdpWire.cs","$mod/net/DiamondLink.cs",
    "$mod/character/FrameSamples.cs","$mod/character/NativeFrameCatalog.cs","$mod/character/NativeRemote.cs","$mod/character/RemoteVisual.cs",
    "$PSScriptRoot/DiagnosticPlugin.cs","$PSScriptRoot/StashRuntime.cs","$PSScriptRoot/WithdrawalLedger.cs","$mod/deposit/StashLink.cs","$PSScriptRoot/WithdrawalWire.cs","$PSScriptRoot/WithdrawalRuntime.cs","$PSScriptRoot/NativeDeposit.cs","$mod/recovery/SlotContent.cs")
$prior95="$mod/build/deposit-0.9.5-1819dbdf"
if((Get-FileHash "$prior95/HerosAdventureCoop.Diagnostics.dll").Hash -cne '1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'){throw 'Prior verified deposit release changed'}
foreach($e in (Get-Content "$prior95/build.json" -Raw|ConvertFrom-Json).Sources){if((Get-FileHash "$mod/$($e.File)").Hash -cne $e.SHA256){throw "Prior deposit source changed: $($e.File)"}}
$verified94="$mod/build/team-stash-0.9.4-bd9c91ed"
if((Get-FileHash "$verified94/HerosAdventureCoop.Diagnostics.dll").Hash -cne 'BD9C91ED909C06F1E05DFC1DB03D9135EFB18631FAAF35690A4A666497A27CAB'){throw '0.9.4 archive mismatch'}
$baseline92="$mod/build/recovery-0.9.2-21d9fdab/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $baseline92).Hash -cne '21D9FDAB43BC945E027445BBC6E90F4876A159E4682C688AA17148D67825CB24'){throw '0.9.2 archive mismatch'}
$verified="$mod/build/personal-loot-0.9.3-d26f4d9b"
if((Get-FileHash "$verified/HerosAdventureCoop.Diagnostics.dll").Hash -cne 'D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'){throw 'Verified 0.9.3 binary differs'}
foreach($e in (Get-Content "$verified/build.json" -Raw|ConvertFrom-Json).Sources){
    if((Get-FileHash "$mod/$($e.File)").Hash -cne $e.SHA256){throw "Verified 0.9.3 source differs: $($e.File)"}
}
$options=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/out:$dll")
$table=(Resolve-Path "$mod/character/bin/native-frames.txt").Path
if((Get-FileHash $table).Hash -ne '15160B5CCA5182EE0AFEEA2E4EC7A00823442D7B023894C734BD5E3418FEF6E2'){throw 'Unexpected native frame table'}
$options+="/resource:$table,Hero.NativeFrames"
$options+=@($refs|ForEach-Object {"/reference:$_"})
& "$sdk/dotnet.exe" $compiler @options @sources
if($LASTEXITCODE){throw "Compilation failed ($LASTEXITCODE)"}
Get-FileHash -LiteralPath $dll

$files=@($PSCommandPath)+$sources+@($table)
$inputs=@(foreach($file in $files){
    $f=Get-Item -LiteralPath $file
    [pscustomobject]@{File=$f.FullName.Substring($mod.Length+1).Replace('\','/');SHA256=(Get-FileHash $f.FullName).Hash}
})
[pscustomobject]@{Version='0.9.6.0';Mode='JoinWithdrawal';SHA256=(Get-FileHash $dll).Hash;Baseline091=$manifest.SHA256;Baseline09=(Get-FileHash $prior).Hash;Baseline08=(Get-FileHash $baseline).Hash;Sources=$inputs}|ConvertTo-Json -Depth 4|Set-Content "$bin/build.json" -Encoding UTF8
