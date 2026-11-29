[CmdletBinding()]
param([switch]$Force)
$ErrorActionPreference='Stop'
$dev=Split-Path $PSScriptRoot
$mod=Split-Path $dev
$project=Split-Path $mod
$game="$project/test-install"
$seed='8F46D67A287B214041BDA8CC3CC4A03F0906C05C83FFABB7BE6E10747FF2E8C6'
$archive="$mod/build/replay-0.9.7-8f46d67a"
$name='HerosAdventureCoop.Diagnostics.dll'
function Hash($p){(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash}
& "$dev/Build.ps1"
$baseline=Get-Content "$archive/build.json" -Raw | ConvertFrom-Json
if ((Hash "$archive/$name") -cne $seed -or $baseline.SHA256 -cne $seed -or
    (Hash "$dev/bin/$name") -cne $seed) { throw 'Unexpected recovery candidate' }
$out=[IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$verifier=Hash "$dev/desktop/Verify-DesktopPolicy.ps1"
$source=Hash "$PSScriptRoot/DesktopPolicy.cs"
$recipe=Hash $PSCommandPath
$key="$($baseline.InputSHA256)/$verifier/$source/$recipe"
if (!$Force -and (Test-Path "$out/build.json") -and (Test-Path "$out/$name")) {
    $prior=Get-Content "$out/build.json" -Raw | ConvertFrom-Json
    if ($prior.Input -ceq $key -and (Hash "$out/$name") -ceq $prior.SHA256) {
        Write-Output $prior.SHA256
        return
    }
}
$sources=@(foreach ($entry in $baseline.Sources) {
    $path="$mod/$($entry.File)"
    if ((Hash $path) -cne $entry.SHA256) { throw "Recovery source changed: $path" }
    if ($entry.File -ceq 'withdrawal/StashRuntime.cs') {
        $text=[IO.File]::ReadAllText($path)
        $needle='n.GetIPProperties().UnicastAddresses.Count > 0))'
        if ([regex]::Matches($text,[regex]::Escape($needle)).Count -ne 1) { throw 'Unknown offline scope check' }
        $text=$text.Replace($needle,'n.GetIPProperties().UnicastAddresses.Count > 0) && !DesktopPolicy.Verify(role))')
        [IO.File]::WriteAllText("$out/StashRuntime.cs",$text)
        "$out/StashRuntime.cs"
    } elseif ($entry.File.EndsWith('.cs')) { $path }
})
[IO.File]::WriteAllText("$out/DesktopBuild.cs",'namespace HerosAdventureCoop; internal static class DesktopBuild { internal const string VerifierHash = "'+$verifier+'"; }')
$sdk="$env:ProgramFiles/dotnet"
$compiler="$sdk/sdk/10.0.404/Roslyn/bincore/csc.dll"
$argsCsc=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+',"/pathmap:$mod=/_/mod",
    "/out:$out/$name","/resource:$mod/character/bin/native-frames.txt,Hero.NativeFrames")
foreach ($ref in $baseline.References) {
    $filename,$expected=$ref -split ' ',2
    $path=@("$game/dotnet/$filename","$game/BepInEx/core/$filename","$project/offline-inspector/interop/$filename") |
        Where-Object { (Test-Path -LiteralPath $_ -PathType Leaf) -and (Hash $_) -ceq $expected } | Select-Object -First 1
    if (!$path) { throw "Missing pinned reference $filename" }
    $argsCsc+="/reference:$path"
}
& "$sdk/dotnet.exe" $compiler @argsCsc @sources "$PSScriptRoot/DesktopPolicy.cs" "$out/DesktopBuild.cs"
if ($LASTEXITCODE -or [Reflection.AssemblyName]::GetAssemblyName("$out/$name").Version -ne [version]'0.9.7.0') {
    throw 'Desktop build failed'
}
$hash=Hash "$out/$name"
[ordered]@{Version='0.9.7.0';Target='desktop';SHA256=$hash;BaseSHA256=$seed;VerifierSHA256=$verifier;Input=$key} |
    ConvertTo-Json | Set-Content "$out/build.json" -Encoding UTF8
Write-Output $hash
