$ErrorActionPreference='Stop'
if($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke\collectible-regressions'){throw 'Offline test guest only'}
$out='C:\HeroResults'
try{
    if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External guest networking is up'}
    if(@(Get-NetUDPEndpoint -LocalPort 37981 -ErrorAction SilentlyContinue).Count){throw 'Dedicated simulator port 37981 is occupied'}
    $pins=Get-Content "$PSScriptRoot/pins.json" -Raw|ConvertFrom-Json
    foreach($f in (Get-Content "$PSScriptRoot/manifest.json" -Raw|ConvertFrom-Json)){
        $p=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot $f.File))
        if(!$p.StartsWith("$PSScriptRoot\",[StringComparison]::OrdinalIgnoreCase) -or (Get-FileHash $p).Hash -cne $f.SHA256){throw 'Fixture pin mismatch'}
    }
    $testRoot='C:\HeroSmoke\collectible-transport'
    if((Get-Content "$out/collectible-transport.status" -Raw).Trim() -ne 'PASS'){throw 'Independent runtime has not passed its staged verification'}
    $env:DOTNET_ROOT="$testRoot/runtime";$env:Path="$env:DOTNET_ROOT;$env:Path";$env:DOTNET_MULTILEVEL_LOOKUP='0'
    function RunSuite([string]$label,[string]$app,[string[]]$extra){
        $log="$out/collectible-regression-$label.log"
        & "$env:DOTNET_ROOT/dotnet.exe" "$PSScriptRoot/$app/$app.dll" @extra 2>&1|Out-File $log -Encoding utf8
        if($LASTEXITCODE){throw "$label exited $LASTEXITCODE"}
    }
    RunSuite 'mock' 'Mock' @()
    foreach($which in 'candidate','archive'){
        if($which -eq 'candidate'){$file="$PSScriptRoot/release/HerosAdventureCoop.Diagnostics.dll";$hash=$pins.CandidateSHA256}
        else{$file="$testRoot/archive09/HerosAdventureCoop.Diagnostics.dll";$hash=$pins.ArchivedSHA256}
        if((Get-FileHash $file).Hash -cne $hash){throw "$which pin mismatch"}
        $env:HERO_QA_RELEASE_FILE=$file;$env:HERO_QA_RELEASE_SHA256=$hash
        RunSuite "$which-network" 'NetworkTests' @()
        RunSuite "$which-simulator" 'SimulatorTests' @($file,"$PSScriptRoot/Simulator/Simulator.dll")
    }
    $pins|ConvertTo-Json|Set-Content "$out/collectible-regression-pins.json" -Encoding UTF8
    'PASS'|Set-Content "$out/collectible-regression.status"
}catch{$_|Out-String|Set-Content "$out/collectible-regression-error.txt";'FAIL'|Set-Content "$out/collectible-regression.status";exit 1}
