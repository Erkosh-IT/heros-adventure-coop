$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke\collectible-transport' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Run only in the offline QA Sandbox'}
$out='C:\HeroResults'
try{
    if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External guest networking is enabled'}
    $manifest=Get-Content -LiteralPath "$PSScriptRoot/manifest.json" -Raw | ConvertFrom-Json
    foreach($f in $manifest){
        $p=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot $f.File))
        if(!$p.StartsWith("$PSScriptRoot\",[StringComparison]::OrdinalIgnoreCase) -or
            (Get-FileHash -LiteralPath $p).Hash -cne $f.SHA256){throw 'Fixture pin mismatch'}
    }
    $env:DOTNET_ROOT="$PSScriptRoot/runtime";$env:DOTNET_MULTILEVEL_LOOKUP='0'
    & "$env:DOTNET_ROOT/dotnet.exe" "$PSScriptRoot/app/CollectibleTests.dll" "$PSScriptRoot/archive/HerosAdventureCoop.Diagnostics.dll" "$PSScriptRoot/archive09/HerosAdventureCoop.Diagnostics.dll" 2>&1 |
        Out-File "$out/collectible-transport.log" -Encoding utf8
    if($LASTEXITCODE -ne 0){throw "Fixture exited $LASTEXITCODE"}
    'PASS'|Set-Content "$out/collectible-transport.status"
}catch{$_|Out-String|Add-Content "$out/collectible-transport.log";'FAIL'|Set-Content "$out/collectible-transport.status";exit 1}
