param([ValidateSet('Fast','Integration','Release')][string]$Tier='Fast',[string]$Run,[switch]$VerifyRecorded)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$out=[IO.Directory]::CreateDirectory("$mod/build/qa103/$([guid]::NewGuid().ToString('N'))").FullName
$clock=[Diagnostics.Stopwatch]::StartNew()
$r=[ordered]@{Tier=$Tier;Status='FAIL'}
try{
    if($Tier -ne 'Fast' -and !$Run){throw 'Specify the isolated two-client capture with -Run'}
    if($VerifyRecorded){
        $deployment=Get-Content "$Run/control/battle100-pilot.json" -Raw|ConvertFrom-Json
        if($deployment.Pilot -cnotmatch '^[0-9A-F]{64}$'){throw 'Invalid deployment pin'}
        $bin="$mod/build/battle-0.10.3-$($deployment.Pilot.Substring(0,8).ToLowerInvariant())"
    }else{
        $bin="$PSScriptRoot/companion/bin"
        & "$PSScriptRoot/companion/Build-Incremental.ps1" *> "$out/build.log"
        $r.BuildSeconds=[math]::Round($clock.Elapsed.TotalSeconds,2)
    }
    $pin=Get-Content "$bin/build.json" -Raw|ConvertFrom-Json
    if($pin.Version -cne '0.10.3' -or (Get-FileHash "$bin/HerosAdventureCoop.BattlePilot.dll").Hash -cne $pin.SHA256){throw 'Candidate identity differs'}
    if($VerifyRecorded -and ($deployment.Pilot -cne $pin.SHA256 -or $deployment.Candidate -cne $pin.Core)){throw 'Wrong captured pair'}
    $r.Pilot=$pin.SHA256
    $r.Core=$pin.Core
    if($Tier -in 'Fast','Release'){
        & dotnet run -c Release --project "$PSScriptRoot/tests/SkillTests.csproj" *> "$out/skills.log"
        if($LASTEXITCODE){throw "Focused skill tests failed in $out/skills.log"}
        $r.Checks=@(Select-String -Path "$out/skills.log" -Pattern '^PASS ').Count
    }
    if($Tier -ne 'Fast'){
        & "$PSScriptRoot/qa/Verify-Skill.ps1" -Run $Run -Pilot $pin.SHA256 -Core $pin.Core -OutputDirectory $out *> "$out/integration.log"
        $index="$Run/results/battle103-$($pin.SHA256.Substring(0,8))-skill.json"
        & dotnet run -c Release --project "$PSScriptRoot/analysis/GraphDelta.csproj" -- $index "$out/graph-deltas.json" *> "$out/graph.log"
        if($LASTEXITCODE){throw "Graph evidence differs; see $out/graph.log"}
        $r.Evidence=(Resolve-Path $Run).Path
    }
    if($Tier -eq 'Release'){
        $capture=Get-Content $index -Raw|ConvertFrom-Json
        $return=Get-Content "$Run/results/npc99-$($capture.After)-Host/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json
        $cleanup=$return.Battle.LastTrial|ConvertFrom-Json
        if($null -eq $cleanup.Registered -or $cleanup.Registered -or $cleanup.Registry -ne $cleanup.RegistryBefore -or
           $cleanup.Counter -ne $cleanup.CounterBefore -or $cleanup.Party -ne $cleanup.PartyBefore){throw 'Temporary fighter cleanup unverified'}
        foreach($role in 'Host','Join'){
            $exitFiles=@(Get-ChildItem "$Run/results" -Filter "$($capture.Closed)-$role-exit-*.txt")
            if($exitFiles.Count -ne 1 -or (Get-Content $exitFiles[0].FullName -Raw) -notmatch '^exit=0\s'){throw "Missing normal $role exit following native save"}
        }
        & dotnet run -c Release --project "$PSScriptRoot/release/CombatRegressions.csproj" *> "$out/combat-regressions.log"
        if($LASTEXITCODE){throw "Combat regressions failed; see $out/combat-regressions.log"}
        $r.CombatChecks=@(Select-String -Path "$out/combat-regressions.log" -Pattern '^PASS ').Count
        & "$mod/battle102/qa/Verify-Archives102.ps1" -OutputDirectory $out *> "$out/archives.log"
        & "$PSScriptRoot/companion/Build.ps1" -OutputDirectory "$out/reproduction" *> "$out/reproduction.log"
        if((Get-FileHash "$out/reproduction/HerosAdventureCoop.BattlePilot.dll").Hash -cne $pin.SHA256){throw 'Rebuild differs'}
    }
    $r.Status='PASS'
}catch{$r.Error=$_.Exception.Message;throw}
finally{
    $r.Seconds=[math]::Round($clock.Elapsed.TotalSeconds,2)
    $r|ConvertTo-Json|Set-Content "$out/result.json" -Encoding UTF8
    Write-Host "$($r.Status) $Tier $out"
}
