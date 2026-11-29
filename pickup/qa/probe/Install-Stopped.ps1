$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke\qa-probe' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Offline game QA guest only'}
try{
    if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External network enabled'}
    if(Get-Process -Name Wulin -ErrorAction SilentlyContinue){throw 'Both guest-local games must be stopped normally'}
    $name='HerosAdventureCoop.QA.ShrineEligibility.dll';$src=Join-Path $PSScriptRoot $name
    $pin=(Get-Content "$PSScriptRoot/probe-pin.txt" -Raw).Trim()
    $prod=(Get-Content 'C:\HeroSmoke\character-release.json' -Raw|ConvertFrom-Json).SHA256
    if($prod -cne '1FD27AE673CF6857066F29DE083F742EE9A76DA8174B52D6A15ECAFCBB654E5F' -or
        $pin -notmatch '^[A-F0-9]{64}$' -or (Get-FileHash $src).Hash -cne $pin -or
        [Reflection.AssemblyName]::GetAssemblyName($src).Name -cne 'HerosAdventureCoop.QA.ShrineEligibility'){throw 'Unexpected production build or probe identity'}
    $rows=foreach($role in 'Host','Join'){
        $game="C:\HeroDual\$role";$last=Get-ChildItem -LiteralPath $game -File -Filter 'process-*.json'|Sort-Object LastWriteTimeUtc -Descending|Select-Object -First 1
        $p=Get-Content $last.FullName -Raw|ConvertFrom-Json
        if($p.Profile -cne "C:\Users\Hero$role" -or $p.Account -cne "Hero$role" -or
            (Get-Content "$game/exit-$($p.Attempt).txt" -Raw) -notmatch '^exit=0 ' -or
            (Get-FileHash "$game/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $prod -or
            (Get-FileHash "$game/Wulin.exe").Hash -cne 'BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174' -or
            (Get-FileHash "$game/Wulin_Data/Plugins/x86_64/steam_api64.dll").Hash -cne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw "Wrong stopped instance or pinned files for $role"}
        $dst="$game/BepInEx/plugins/$name"
        if((Test-Path -LiteralPath $dst) -and (Get-FileHash $dst).Hash -cne $pin){throw 'Conflicting observer already present'}
        [pscustomobject]@{Role=$role;StoppedPID=$p.PID;Attempt=$p.Attempt;Probe=$dst;ProductionSHA256=$prod;ProbeSHA256=$pin}
    }
    foreach($row in $rows){
        if(!(Test-Path -LiteralPath $row.Probe)){Copy-Item -LiteralPath $src -Destination $row.Probe}
        if((Get-FileHash $row.Probe).Hash -cne $pin){throw 'Observer staging verification failed'}
    }
    $rows|ConvertTo-Json|Set-Content 'C:\HeroResults\pickup-eligibility-install.json' -Encoding UTF8
}catch{$_|Out-String|Set-Content 'C:\HeroResults\pickup-eligibility-install-error.txt';exit 1}
