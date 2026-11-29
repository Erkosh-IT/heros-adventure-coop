$ErrorActionPreference = 'Stop'
$modRoot = $PSScriptRoot
$testRoot = [IO.Path]::GetFullPath((Join-Path $modRoot '..\test-install'))
$identity = Get-Content -LiteralPath (Join-Path $modRoot '..\identity.json') -Raw | ConvertFrom-Json
foreach ($pin in $identity.Hashes) {
    $file = Join-Path $testRoot $pin.File
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $pin.SHA256) {
        throw "Game fingerprint changed: $($pin.File). Regenerate and review the offline wrappers for the new build."
    }
}
$sdkRoot = Join-Path $env:ProgramFiles 'dotnet\sdk\10.0.404'
$compiler = Join-Path $sdkRoot 'Roslyn\bincore\csc.dll'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Expected local SDK 10.0.404 is unavailable.' }
$runtimeRoot = Join-Path $testRoot 'dotnet'
$coreRoot = Join-Path $testRoot 'BepInEx\core'
$references = @()
foreach ($file in Get-ChildItem -LiteralPath $runtimeRoot -Filter '*.dll') {
    try { [void][Reflection.AssemblyName]::GetAssemblyName($file.FullName); $references += $file.FullName }
    catch [BadImageFormatException] { } # Native runtime libraries are not C# references.
}
foreach ($name in @('BepInEx.Core.dll','BepInEx.Unity.IL2CPP.dll','Il2CppInterop.Runtime.dll','0Harmony.dll')) {
    $path = Join-Path $coreRoot $name
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing reference: $name" }
    $references += $path
}
$interopRoot = [IO.Path]::GetFullPath((Join-Path $modRoot '..\offline-inspector\interop'))
foreach ($name in @('Assembly-CSharp.dll','UnityEngine.CoreModule.dll','UnityEngine.UIModule.dll','UnityEngine.UI.dll','UnityEngine.InputLegacyModule.dll','UnityEngine.ScreenCaptureModule.dll','Il2Cppmscorlib.dll','GamePlugins.InspectorEnhance.Runtime.dll')) {
    $path = Join-Path $interopRoot $name
    if (-not (Test-Path -LiteralPath $path)) { throw "Generate offline wrappers first: missing $name" }
    $references += $path
}
$outputRoot = Join-Path $modRoot 'bin'
New-Item -ItemType Directory -Force $outputRoot | Out-Null
$compilerArgs = @('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',
    "/out:$outputRoot\HerosAdventureCoop.Diagnostics.dll")
$compilerArgs += $references | ForEach-Object { "/reference:$_" }
$compilerArgs += (Get-ChildItem -LiteralPath (Join-Path $modRoot 'src') -Filter '*.cs').FullName
$compilerArgs += (Get-ChildItem -LiteralPath (Join-Path $modRoot 'net') -Filter '*.cs').FullName
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
& (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe') $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "Diagnostic build failed: $LASTEXITCODE" }
Get-FileHash -LiteralPath (Join-Path $outputRoot 'HerosAdventureCoop.Diagnostics.dll') -Algorithm SHA256




