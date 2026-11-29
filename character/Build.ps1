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
$baseline=Join-Path $mod 'build/network-0.7.0-offline-tested/HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash -LiteralPath $baseline).Hash -ne '82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'){throw 'Baseline fingerprint changed'}
$sdk=Join-Path $env:ProgramFiles 'dotnet'
$compiler=Join-Path $sdk 'sdk/10.0.404/Roslyn/bincore/csc.dll'
$refs=@(foreach($f in Get-ChildItem "$game/dotnet" -Filter '*.dll'){
    try{[void][Reflection.AssemblyName]::GetAssemblyName($f.FullName);$f.FullName}catch [BadImageFormatException]{}
})
foreach($f in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','0Harmony'){
    $refs+=(Resolve-Path "$game/BepInEx/core/$f.dll").Path
}
foreach($f in 'Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.UIModule','UnityEngine.UI','UnityEngine.InputLegacyModule','UnityEngine.ScreenCaptureModule','UnityEngine.AnimationModule','ModShare.Runtime','Il2Cppmscorlib','GamePlugins.InspectorEnhance.Runtime'){
    $refs+=(Resolve-Path "$wrappers/$f.dll").Path
}
$bin=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$dll=Join-Path $bin 'HerosAdventureCoop.Diagnostics.dll'
$sources=@("$mod/src/MapProjection.cs","$mod/src/SaveIsolationProbe.cs")+
    @(Get-ChildItem "$mod/net" -Filter '*.cs'|Sort-Object Name|ForEach-Object FullName)+
    @(Get-ChildItem $PSScriptRoot -Filter '*.cs'|Sort-Object Name|ForEach-Object FullName)
$options=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/out:$dll")
$bundle=Join-Path $game 'Wulin_Data/StreamingAssets/aa/StandaloneWindows64/chara_assets_all.bundle'
if((Get-FileHash -LiteralPath $bundle).Hash -ne '2F03B9881A51CB3487CD3B8444E9529AC8FD4EB105624081599DBC41A1EB1900'){throw 'Character asset bundle changed'}
if(!('HeroClipInspector' -as [type])){Add-Type -Path "$PSScriptRoot/research/InspectClip.cs"}
$inspector=[HeroClipInspector]::new($bundle);$null=$inspector.Inspect()
$table=Join-Path $bin 'native-frames.txt'
[IO.File]::WriteAllLines($table,$inspector.Catalog,[Text.UTF8Encoding]::new($false))
$options+="/resource:$table,Hero.NativeFrames"
$options+=@($refs|ForEach-Object {"/reference:$_"})
& "$sdk/dotnet.exe" $compiler @options @sources
if($LASTEXITCODE){throw "Compilation failed ($LASTEXITCODE)"}
Get-FileHash -LiteralPath $dll
