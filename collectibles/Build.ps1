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
$sdk=Join-Path $env:ProgramFiles 'dotnet'
$compiler=Join-Path $sdk 'sdk/10.0.404/Roslyn/bincore/csc.dll'
$refs=@(foreach($f in Get-ChildItem "$game/dotnet" -Filter '*.dll'){
    try{[void][Reflection.AssemblyName]::GetAssemblyName($f.FullName);$f.FullName}catch [BadImageFormatException]{}
})
foreach($f in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','0Harmony'){
    $refs+=(Resolve-Path "$game/BepInEx/core/$f.dll").Path
}
foreach($f in 'Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.UIModule','UnityEngine.UI','UnityEngine.InputLegacyModule','UnityEngine.ScreenCaptureModule','UnityEngine.AnimationModule','ModShare.Runtime','Il2Cppmscorlib','GamePlugins.InspectorEnhance.Runtime','XNode'){
    $refs+=(Resolve-Path "$wrappers/$f.dll").Path
}
$bin=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$dll=Join-Path $bin 'HerosAdventureCoop.Diagnostics.dll'
$sources=@("$mod/src/MapProjection.cs","$mod/src/SaveIsolationProbe.cs")+
    @("$mod/net/UdpWire.cs","$mod/interaction/net/DiamondLink.cs")+
    @(Get-ChildItem "$PSScriptRoot/net" -Filter '*.cs'|Sort-Object Name|ForEach-Object FullName)+
    @(Get-ChildItem "$mod/character" -Filter '*.cs'|Where-Object Name -ne 'DiagnosticPlugin.cs'|Sort-Object Name|ForEach-Object FullName)+
    @(Get-ChildItem $PSScriptRoot -Filter '*.cs'|Sort-Object Name|ForEach-Object FullName)
$options=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/out:$dll")
$table=(Resolve-Path "$mod/character/bin/native-frames.txt").Path
if((Get-FileHash $table).Hash -ne '15160B5CCA5182EE0AFEEA2E4EC7A00823442D7B023894C734BD5E3418FEF6E2'){throw 'Unexpected native frame table'}
$options+="/resource:$table,Hero.NativeFrames"
$options+=@($refs|ForEach-Object {"/reference:$_"})
& "$sdk/dotnet.exe" $compiler @options @sources
if($LASTEXITCODE){throw "Compilation failed ($LASTEXITCODE)"}
Get-FileHash -LiteralPath $dll
