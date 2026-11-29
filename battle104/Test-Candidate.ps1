param([ValidateSet('Fast','Integration','Release')][string]$Tier='Fast',[string]$Run,[switch]$VerifyRecorded)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$out=[IO.Directory]::CreateDirectory("$mod/build/qa104/$([guid]::NewGuid().ToString('N'))").FullName
$clock=[Diagnostics.Stopwatch]::StartNew()
$r=[ordered]@{Tier=$Tier;Status='FAIL'}
try{
    if($Tier -ne 'Fast' -and !$Run){throw 'Specify the isolated two-client capture with -Run'}
    if($VerifyRecorded){
        $deployment=Get-Content "$Run/control/battle100-pilot.json" -Raw|ConvertFrom-Json
        if($deployment.Pilot -cnotmatch '^[0-9A-F]{64}$'){throw 'Invalid deployment pin'}
        $bin="$mod/build/battle-0.10.4-$($deployment.Pilot.Substring(0,8).ToLowerInvariant())"
    }else{
        $bin="$PSScriptRoot/companion/bin"
        & "$PSScriptRoot/companion/Build-Incremental.ps1" *> "$out/build.log"
        $r.BuildSeconds=[math]::Round($clock.Elapsed.TotalSeconds,2)
    }
    $pin=Get-Content "$bin/build.json" -Raw|ConvertFrom-Json
    if($pin.Version -cne '0.10.4' -or (Get-FileHash "$bin/HerosAdventureCoop.BattlePilot.dll").Hash -cne $pin.SHA256){throw 'Candidate identity differs'}
    if($VerifyRecorded -and ($deployment.Pilot -cne $pin.SHA256 -or $deployment.Candidate -cne $pin.Core)){throw 'Wrong captured pair'}
    $r.Pilot=$pin.SHA256
    $r.Core=$pin.Core
    if($Tier -in 'Fast','Release'){
        & dotnet run -c Release --project "$PSScriptRoot/tests/SkillTests.csproj" *> "$out/skills.log"
        if($LASTEXITCODE){throw "Focused skill tests failed in $out/skills.log"}
        $r.Checks=@(Select-String -Path "$out/skills.log" -Pattern '^PASS ').Count
        & dotnet run -c Release --project "$PSScriptRoot/analysis/admission/Admission.csproj" -- "$bin/HerosAdventureCoop.BattlePilot.dll" "$mod/build/thelastgame-dual-c8a2b78123/results" "$mod/build/thelastgame-dual-d972d7869a/results" "$out/rank-one-admission.json" *> "$out/admission.log"
        if($LASTEXITCODE){throw "Archived native rank-one donor regression; see $out/admission.log"}
    }
    if($Tier -ne 'Fast'){
        & "$PSScriptRoot/qa/Verify-Skill.ps1" -Run $Run -Pilot $pin.SHA256 -Core $pin.Core -OutputDirectory $out *> "$out/integration.log"
        $index="$Run/results/battle104-$($pin.SHA256.Substring(0,8))-skill.json"
        & dotnet run -c Release --project "$mod/battle103/analysis/GraphDelta.csproj" -- $index "$out/graph-deltas.json" *> "$out/graph.log"
        if($LASTEXITCODE){throw "Graph evidence differs; see $out/graph.log"}
        & "$PSScriptRoot/analysis/GraphTimeline.ps1" -Index $index -OutputFile "$out/graph-timeline.json"
        & "$PSScriptRoot/analysis/Compare-Profiles.ps1" -Index $index -OutputFile "$out/profile-comparisons.json"
        $r.Evidence=(Resolve-Path $Run).Path
    }
    if($Tier -eq 'Release'){
        & "$PSScriptRoot/qa/Verify-RankOne.ps1" -Run $Run -Pilot $pin.SHA256 -Core $pin.Core -OutputDirectory $out *> "$out/rank-one-native.log"
        & "$PSScriptRoot/analysis/Compare-NativeDuel.ps1" -OutputFile "$out/solo-duel.json"
        $baseline="$mod/build/battle-0.10.3-d9cc7369"
        if((Get-FileHash "$baseline/HerosAdventureCoop.BattlePilot.dll").Hash -cne 'D9CC7369B3602E8C04D2D35DA09CCD2559BDE7B3750E6D2A708AB6E0C3FAAF52' -or
           (Get-FileHash "$baseline/build.json").Hash -cne '2B50750A401D5930D4596A3F097E2035BED3DE21D7665163B3781B7E7B68ECD2' -or
           (Get-FileHash "$baseline/source.zip").Hash -cne 'EF08E3C7EF702665BF09E94898D19B7A73DC598FF08E7F8C972AC661F5467955'){throw '0.10.3 archive integrity mismatch'}
        $capture=Get-Content $index -Raw|ConvertFrom-Json
        $return=Get-Content "$Run/results/npc99-$($capture.After)-Host/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json
        $finish=Get-Content "$Run/results/npc99-$($capture.Finished)-Host/readback.json" -Encoding UTF8 -Raw|ConvertFrom-Json
        $cleanup=$return.Battle.LastTrial|ConvertFrom-Json
        if($finish.PID -ne $capture.HostPID -or !$finish.Native.Roaming -or !$finish.Native.Control -or
           $finish.Battle.Registry.Count -ne $cleanup.RegistryBefore -or $finish.Battle.Registry.Counter -ne $cleanup.CounterBefore -or
           $null -eq $cleanup.Registered -or $cleanup.Registered -or $cleanup.Party -ne $cleanup.PartyBefore){throw 'Temporary fighter cleanup at return unverified'}
        foreach($sample in $finish,$return){
            $witness=$sample.Battle.RegistryWitness
            if($null -eq $witness.BoundFighterPresent -or $witness.BoundFighterPresent -or
                $witness.PartyIds.Count -ne 1 -or $witness.PartyIds[0] -ne $sample.Battle.DonorSkill.InstanceId){throw 'Unexpected persistent joint fighter'}
        }
        # The later readback may follow native spawning during roaming. Account for every allocated ID.
        $delta=$cleanup.Counter-$cleanup.CounterBefore
        $added=@($return.Battle.RegistryWitness.Recent|Where-Object Id -gt $cleanup.CounterBefore|Sort-Object Id)
        if($delta -lt 0 -or $delta -ne $cleanup.Registry-$cleanup.RegistryBefore -or $delta -ne $added.Count -or
            $cleanup.Registry -ne $return.Battle.Registry.Count -or $cleanup.Counter -ne $return.Battle.Registry.Counter){throw 'Unaccounted native registry changes'}
        for($n=0;$n -lt $delta;$n++){
            $npc=$added[$n]
            if($npc.Id -ne ($cleanup.CounterBefore+$n+1) -or $npc.Template -le 0 -or $npc.Template -eq $return.Battle.DonorSkill.TempleteUid -or
                $npc.Map -ne $return.Native.Map -or $npc.Name -cne 'Passerby'){throw 'Unexpected new native character after roaming resumed'}
        }
        [ordered]@{Cleanup=$cleanup;FirstRoaming=$capture.Finished;LaterReadback=$capture.After;AdditionalNativeResidents=$added}|
            ConvertTo-Json -Depth 5|Set-Content "$out/registry.json" -Encoding UTF8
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
