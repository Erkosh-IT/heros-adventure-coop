$ErrorActionPreference = 'Stop'
$mod = (Resolve-Path "$PSScriptRoot/../..").Path
$project = Split-Path $mod
$game = "$project/test-install"
$manifest = Get-Content -LiteralPath "$PSScriptRoot/../bin/build.json" -Raw | ConvertFrom-Json
$refs = foreach ($line in $manifest.References) {
    $name, $hash = $line -split ' ',2
    $paths = @("$game/dotnet/$name","$game/BepInEx/core/$name","$project/offline-inspector/interop/$name")
    $resolved = $paths | Where-Object { (Test-Path -LiteralPath $_ -PathType Leaf) -and (Get-FileHash -LiteralPath $_).Hash -ceq $hash } | Select-Object -First 1
    if (!$resolved) { throw "Missing pinned compiler reference $name" }
    "/reference:$resolved"
}
$src = @('net/UdpWire.cs','withdrawal/WithdrawalWire.cs','battle100/native/GuestCombatDescriptor.cs',
    'battle100/loadout/GuestStarterLoadout.cs','battle100/experimental/NativeSummonTrial.cs','battle100/experimental/StarterProjection.cs',
    'battle100/actions/DefenceChannel.cs','battle100/actions/NativeDefenceWitness.cs','battle100/actions/NativeDefenceGate.cs')
$src = @($src | ForEach-Object {"$mod/$_"})
$out = [IO.Directory]::CreateDirectory("$PSScriptRoot/bin").FullName
$dll = "$out/NativeDefenceWitness.dll"
$compiler = "$env:ProgramFiles/dotnet/sdk/10.0.404/Roslyn/bincore/csc.dll"
& dotnet $compiler /nologo /target:library /nostdlib+ /langversion:latest /deterministic+ "/pathmap:$mod=/_/mod" "/out:$dll" @refs @src
if ($LASTEXITCODE) { throw "Witness compilation failed ($LASTEXITCODE)" }
Write-Output "PASS isolated native Defence experiment compiled against candidate references $((Get-FileHash -LiteralPath $dll).Hash)"
