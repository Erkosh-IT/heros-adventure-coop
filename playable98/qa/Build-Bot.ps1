param([switch]$Cut)
$ErrorActionPreference='Stop'
$project=(Resolve-Path "$PSScriptRoot/../../..").Path
$stage="$project/test-install"
$wrappers="$project/offline-inspector/interop"
if((Get-FileHash "$stage/Wulin_Data/Plugins/x86_64/steam_api64.dll").Hash -ne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Expected TheLastGame/GSE'}
$refs=@(foreach($file in Get-ChildItem "$stage/dotnet" -Filter '*.dll'){
    try{[void][Reflection.AssemblyName]::GetAssemblyName($file.FullName);$file.FullName}catch [BadImageFormatException]{}
})
foreach($lib in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','0Harmony'){
    $refs+=(Resolve-Path "$stage/BepInEx/core/$lib.dll").Path
}
foreach($lib in 'Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.ScreenCaptureModule','UnityEngine.UI','UnityEngine.UIModule','UnityEngine.TextRenderingModule','Unity.TextMeshPro','Il2CppSystem.Core','ModShare.Runtime',
    'Il2Cppmscorlib','GamePlugins.InspectorEnhance.Runtime'){
    $refs+=(Resolve-Path "$wrappers/$lib.dll").Path
}
$bin=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$dll="$bin/HerosAdventureCoop.QA.StashActions.dll"
if($Cut){$dll="$bin/HerosAdventureCoop.QA.StashCut.dll";$sources=@("$PSScriptRoot/InterruptProbe.cs")}else{$sources=@("$PSScriptRoot/StashActions.cs","$PSScriptRoot/StockDialogs.cs")}
$argsList=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/out:$dll")
$argsList+=@($refs|ForEach-Object {"/reference:$_"})
$runtime="$env:ProgramFiles/dotnet"
& "$runtime/dotnet.exe" "$runtime/sdk/10.0.404/Roslyn/bincore/csc.dll" @argsList @sources
if($LASTEXITCODE){throw "Observer compilation failed ($LASTEXITCODE)"}
Get-FileHash -LiteralPath $dll
