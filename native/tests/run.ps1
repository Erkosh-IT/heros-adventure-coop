$ErrorActionPreference = 'Stop'
$native = Split-Path -Parent $PSScriptRoot
$root = (Resolve-Path (Join-Path $native '../..')).Path
$zig = Join-Path $root 'toolchains/zig-x86_64-windows-0.17.1/zig.exe'
$env:ZIG_GLOBAL_CACHE_DIR = Join-Path $root 'toolchains/zig-global-cache'
$env:ZIG_LOCAL_CACHE_DIR = Join-Path $root 'toolchains/zig-local-cache'
$fixture = New-Item -ItemType Directory -Force (Join-Path $native ('build/mock-' + [guid]::NewGuid()))
$proxy = Join-Path $fixture.FullName 'UnityPlayer.dll'
$engine = Join-Path $fixture.FullName 'UnityPlayer.original.dll'
$hostExe = Join-Path $fixture.FullName 'mock_host.exe'
$implib = Join-Path $fixture.FullName 'UnityPlayer.lib'
$marker = Join-Path $fixture.FullName 'coop-isolation.allow'
$optIn = "COOP_ISOLATION_REVIEWED_V1`r`nprofile=coop-profile`r`n"

function Compile([string[]]$CompilerArgs) {
    & $zig cc -target x86_64-windows-gnu -O2 -Wall -Wextra @CompilerArgs
    if ($LASTEXITCODE -ne 0) { throw "Compile failed with exit code $LASTEXITCODE" }
}

function Check([string]$Name, [int]$Expected) {
    & $hostExe
    if ($LASTEXITCODE -ne $Expected) { throw "$Name returned $LASTEXITCODE, expected $Expected" }
    Write-Output "PASS $Name"
}

Push-Location $fixture.FullName
try {
    Compile @('-shared', (Join-Path $PSScriptRoot 'mock_engine.c'), '-o', $engine, '-lole32', '-lshell32', '-ladvapi32', '-luuid')
    Compile @('-shared', (Join-Path $native 'isolation_proxy.c'), (Join-Path $native 'UnityPlayer.def'), "-Wl,--out-implib,$implib", '-o', $proxy, '-lole32', '-lshell32', '-ladvapi32', '-luuid')
    Compile @((Join-Path $PSScriptRoot 'mock_host.c'), $implib, '-o', $hostExe)
    [IO.File]::WriteAllText($marker, $optIn)
    Check 'default build refuses valid marker' 86
    Compile @('-shared', '-DCOOP_ISOLATION_ALLOW_EXECUTION=1', (Join-Path $native 'isolation_proxy.c'), (Join-Path $native 'UnityPlayer.def'), '-o', $proxy, '-lole32', '-lshell32', '-ladvapi32', '-luuid')
    Remove-Item -LiteralPath $marker
    Check 'test build refuses missing marker' 86
    [IO.File]::WriteAllText($marker, 'invalid')
    Check 'test build refuses malformed marker' 86
    [IO.File]::WriteAllText($marker, $optIn)
    Check 'mock engine observes direct and dynamic redirects and denied registry write' 42
}
finally { Pop-Location }
