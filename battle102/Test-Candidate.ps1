param([ValidateSet('Fast','Integration','Release')][string]$Tier='Fast',[string]$Run,[switch]$VerifyRecorded)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$out=[IO.Directory]::CreateDirectory("$mod/build/qa102/$([guid]::NewGuid().ToString('N'))").FullName
$timer=[Diagnostics.Stopwatch]::StartNew()
$r=[ordered]@{Tier=$Tier;Status='FAIL'}
try {
    if($VerifyRecorded){
        $deployment=Get-Content "$Run/control/battle100-pilot.json" -Raw | ConvertFrom-Json
        if($deployment.Pilot -cnotmatch '^[0-9A-F]{64}$'){throw 'Missing deployment hash'}
        $archive="$mod/build/battle-0.10.2-$($deployment.Pilot.Substring(0,8).ToLowerInvariant())"
        $pin=Get-Content "$archive/build.json" -Raw|ConvertFrom-Json
        if($pin.SHA256 -cne $deployment.Pilot -or $pin.Core -cne $deployment.Candidate -or
           (Get-FileHash "$archive/HerosAdventureCoop.BattlePilot.dll").Hash -cne $pin.SHA256){throw 'Recorded deployment differs'}
    }else{
        & "$PSScriptRoot/companion/Build-Incremental.ps1" *> "$out/build.log"
        $pin=Get-Content "$PSScriptRoot/companion/bin/build.json" -Raw|ConvertFrom-Json
        $r.BuildSeconds=[math]::Round($timer.Elapsed.TotalSeconds,2)
    }
    $r.Pilot=$pin.SHA256
    $r.Core=$pin.Core
    if($Tier -eq 'Release'){
        if($pin.SHA256 -cne 'C14ED5030C1D2016F8915BE297389C4E9E15D18A9857FE52EEC148217311969F'){throw 'Unexpected Release candidate'}
        & "$PSScriptRoot/qa/Verify-Archives102.ps1" -OutputDirectory $out *> "$out/archives.log"
        & "$PSScriptRoot/companion/Build.ps1" -OutputDirectory "$out/reproduction" *> "$out/reproduction.log"
        if((Get-FileHash "$out/reproduction/HerosAdventureCoop.BattlePilot.dll").Hash -cne $pin.SHA256){throw 'Reproduction differs from pinned DLL'}
        & dotnet run -c Release --project "$PSScriptRoot/release/CombatRegressions.csproj" *> "$out/combat.log"
        if($LASTEXITCODE){throw "Combat regressions failed; see $out/combat.log"}
        $r.CombatChecks=@(Select-String -Path "$out/combat.log" -Pattern '^PASS ').Count
    }
    if($Tier -in 'Fast','Release'){
        & dotnet run -c Release --project "$PSScriptRoot/tests/SkillTests.csproj" *> "$out/skills.log"
        if($LASTEXITCODE){throw "Learned-skill tests failed; see $out/skills.log"}
        $r.Checks=@(Select-String -Path "$out/skills.log" -Pattern '^PASS ').Count
    }
    if($Tier -ne 'Fast'){
        if(!$Run){throw 'Real two-process capture required'}
        & "$PSScriptRoot/qa/Verify-Skill.ps1" -Run $Run -Pilot $pin.SHA256 -Core $pin.Core -OutputDirectory $out *> "$out/integration.log"
        if($Tier -eq 'Release'){
            & "$PSScriptRoot/qa/Verify-Progression102.ps1" -Run $Run -OutputFile "$out/progression.json"
            & "$PSScriptRoot/qa/Verify-Foundation102.ps1" -Run $Run -OutputFile "$out/foundation.json"
            $r.Evidence=(Resolve-Path $Run).Path
        }
    }
    $r.Status='PASS'
}catch{$r.Error=$_.Exception.Message;throw}
finally{
    $r.Seconds=[math]::Round($timer.Elapsed.TotalSeconds,2)
    $r|ConvertTo-Json|Set-Content "$out/result.json" -Encoding UTF8
    Write-Host "$($r.Status) $Tier $out"
}
