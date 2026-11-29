param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'

$mod = Split-Path $PSScriptRoot
$project = Split-Path $mod
$game = "$project/test-install"
if (!$OutputDirectory) { $OutputDirectory = "$mod/build/dev-tools" }
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$dll = Join-Path $out 'HerosAdventure.DevTools.dll'

$compiler = "$env:ProgramFiles/dotnet/sdk/10.0.404/Roslyn/bincore/csc.dll"
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = (Get-ChildItem "$env:ProgramFiles/dotnet/sdk/*/Roslyn/bincore/csc.dll" | Sort-Object FullName -Descending | Select-Object -First 1).FullName
}
if (!$compiler) { throw 'Roslyn csc.dll not found' }

$refs = @()
foreach ($f in (Get-ChildItem "$game/dotnet/*.dll" | Sort-Object Name)) {
    try { [void][Reflection.AssemblyName]::GetAssemblyName($f.FullName); $refs += $f.FullName } catch [BadImageFormatException] {}
}
foreach ($rel in @(
    "$game/BepInEx/core/BepInEx.Core.dll",
    "$game/BepInEx/core/BepInEx.Unity.IL2CPP.dll",
    "$game/BepInEx/core/Il2CppInterop.Runtime.dll",
    "$game/BepInEx/core/Il2CppInterop.Common.dll",
    "$project/offline-inspector/interop/UnityEngine.CoreModule.dll",
    "$project/offline-inspector/interop/UnityEngine.IMGUIModule.dll",
    "$project/offline-inspector/interop/UnityEngine.InputLegacyModule.dll",
    "$project/offline-inspector/interop/UnityEngine.TextRenderingModule.dll",
    "$project/offline-inspector/interop/GamePlugins.InspectorEnhance.Runtime.dll",
    "$project/offline-inspector/interop/Assembly-CSharp.dll",
    "$project/offline-inspector/interop/ModShare.Runtime.dll",
    "$project/offline-inspector/interop/Il2Cppmscorlib.dll"
)) {
    if (!(Test-Path -LiteralPath $rel)) { throw "Missing reference: $rel" }
    $refs += (Resolve-Path -LiteralPath $rel).Path
}

$argsList = @(
    '/nologo',
    '/target:library',
    '/nostdlib+',
    '/langversion:latest',
    '/deterministic+',
    '/optimize+',
    '/warnaserror+',
    "/out:$dll"
) + ($refs | ForEach-Object { "/reference:$_" }) + @(
    (Join-Path $PSScriptRoot 'DevToolsPlugin.cs')
)

& dotnet $compiler @argsList
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }

$sha = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
Write-Output "Compiled $dll"
Write-Output "SHA256=$sha"
