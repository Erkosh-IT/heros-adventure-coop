$ErrorActionPreference='Stop'
$project=(Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$game=Join-Path $project 'test-install'
$mod=Join-Path $project 'mod'
$baseline=Join-Path $mod 'build/network-0.7.0-offline-tested/HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash -LiteralPath $baseline).Hash -ne '82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'){throw '0.7.0 fingerprint mismatch'}
$references=@(foreach($file in Get-ChildItem "$game/dotnet" -Filter '*.dll'){
    try{[void][Reflection.AssemblyName]::GetAssemblyName($file.FullName);$file.FullName}catch [BadImageFormatException]{}
})
foreach($name in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','0Harmony'){
    $references+=(Resolve-Path "$game/BepInEx/core/$name.dll").Path
}
foreach($name in 'Assembly-CSharp','UnityEngine.CoreModule','Il2Cppmscorlib','ModShare.Runtime','GamePlugins.InspectorEnhance.Runtime'){
    $references+=(Resolve-Path "$project/offline-inspector/interop/$name.dll").Path
}
$output=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$dll=Join-Path $output 'HeroQa.FrameControl.dll'
$sdk=Join-Path $env:ProgramFiles 'dotnet'
$compiler=Join-Path $sdk 'sdk/10.0.404/Roslyn/bincore/csc.dll'
$options=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/out:$dll")
$options+=@($references|ForEach-Object {"/reference:$_"})
& "$sdk/dotnet.exe" $compiler @options "$PSScriptRoot/FrameControl.cs"
if($LASTEXITCODE){throw "Frame sampler compile failed ($LASTEXITCODE)"}
Get-FileHash -LiteralPath $dll
