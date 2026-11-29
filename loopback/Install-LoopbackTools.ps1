[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = 'C:\HeroCoop070'
if (!([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Use the administrator account to stage the reviewed tools.' }
if (Get-Process -Name Wulin -ErrorAction SilentlyContinue) { throw 'Close the game before staging.' }
. "$PSScriptRoot\..\direct\Direct-Evidence.ps1"
foreach ($path in $root,"$root\tools","$root\tools\Deploy-TestCopy.ps1","$root\tools\Direct-Evidence.ps1") { Assert-DirectTrustedPath $path }
foreach ($name in 'Deploy-TestCopy.ps1','Direct-Evidence.ps1') {
    if ((Get-FileHash -LiteralPath "$root\tools\$name").Hash -ne (Get-FileHash -LiteralPath "$PSScriptRoot\..\direct\$name").Hash) {
        throw "Staged deployment helper differs from the reviewed source: $name"
    }
}
$build = & "$root\tools\Deploy-TestCopy.ps1" -Action Verify -Role Host
if ($build.Status -ne 'PASS' -or $build.PluginHash -ne '82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566') { throw 'Expected the pinned 0.7.0 stage.' }
$files = @{}
foreach ($name in 'Start-LoopbackGame.ps1','Set-LoopbackFirewall.ps1','Measure-RemoteDiamond.ps1') { $files[$name] = Join-Path $PSScriptRoot $name }
foreach ($name in 'Simulator.dll','Simulator.deps.json','Simulator.runtimeconfig.json') {
    $files[$name] = Join-Path $PSScriptRoot "../simulator/bin/Release/net10.0/$name"
}
$dest = "$root\loopback-tools"
function Check-Installed($dir) {
    Assert-DirectTrustedPath $dir
    if (@(Get-ChildItem -LiteralPath $dir -Force).Count -ne $files.Count) { throw 'Unexpected tool inventory.' }
    foreach ($name in $files.Keys) {
        $target = Join-Path $dir $name
        Assert-DirectTrustedPath $target
        if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $files[$name]).Hash) { throw "Tool mismatch: $name" }
    }
}
if (!(Test-Path -LiteralPath $dest)) {
    foreach ($source in $files.Values) {
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing $source. Build Simulator in Release first." }
    }
    $pending = "$root\loopback-stage-$([guid]::NewGuid().ToString('N'))"
    $null = New-Item -ItemType Directory -Path $pending
    foreach ($name in $files.Keys) { Copy-Item -LiteralPath $files[$name] -Destination (Join-Path $pending $name) }
    foreach ($item in @((Get-Item $pending)) + @(Get-ChildItem -LiteralPath $pending)) {
        $acl = Get-Acl -LiteralPath $item.FullName
        $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
        Set-Acl -LiteralPath $item.FullName -AclObject $acl
    }
    Check-Installed $pending
    [IO.Directory]::Move($pending,$dest)
}
Check-Installed $dest
"PASS installed simulator and loopback tools at $dest"
