param([ValidateSet('Fast','Integration','Release')][string]$Tier='Fast',[string]$Run,[switch]$VerifyRecorded)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$timer=[Diagnostics.Stopwatch]::StartNew()
$buildSeconds=$null
if($VerifyRecorded){
    if(!$Run -or $Tier -eq 'Fast'){throw 'A real Integration or Release capture is required'}
    $deployed=Get-Content "$Run/control/battle100-pilot.json" -Raw|ConvertFrom-Json
    if($deployed.Pilot -cnotmatch '^[0-9A-F]{64}$'){throw 'Invalid deployment pin'}
    $archive="$mod/build/battle-0.10.1-$($deployed.Pilot.Substring(0,8).ToLowerInvariant())"
    $pin=Get-Content "$archive/build.json" -Raw|ConvertFrom-Json
    if($pin.SHA256 -cne $deployed.Pilot -or $pin.Core -cne $deployed.Candidate -or
       (Get-FileHash "$archive/HerosAdventureCoop.BattlePilot.dll").Hash -cne $pin.SHA256){throw 'Recorded deployment differs from the archive'}
}else{
    & "$PSScriptRoot/companion/Build-Incremental.ps1" | Out-Host
    $buildSeconds=[Math]::Round($timer.Elapsed.TotalSeconds,2)
    $pin=Get-Content "$PSScriptRoot/companion/bin/build.json" -Raw|ConvertFrom-Json
}
$out=[IO.Directory]::CreateDirectory("$mod/build/qa101/$([guid]::NewGuid().ToString('N'))").FullName
$report=[ordered]@{Tier=$Tier;Core=$pin.Core;Pilot=$pin.SHA256;Status='FAIL'}
try{
    if($VerifyRecorded){
        $prior=@(Get-ChildItem "$mod/build/qa101/*/result.json" -File|ForEach-Object {
            $record=Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json
            if($record.Tier -ceq 'Fast' -and $record.Status -ceq 'PASS' -and $record.Pilot -ceq $pin.SHA256 -and $record.Core -ceq $pin.Core){$_.FullName}
        })
        if(!$prior){throw 'Missing passing Fast run for these exact binary hashes'}
        $report.FastEvidence=$prior
    }else{
        $phase=[Diagnostics.Stopwatch]::StartNew()
        & dotnet build "$PSScriptRoot/CombatTests.slnx" -c Release --nologo -v:q | Tee-Object "$out/test-build.txt" | Out-Host
        if($LASTEXITCODE){throw 'Combat test compilation failed'}
        $report.TestBuildSeconds=[Math]::Round($phase.Elapsed.TotalSeconds,2)
        $report.SuiteSeconds=[ordered]@{}
        foreach($suite in 'panel','presenter','action'){
            $arguments=@()
            switch($suite){
                panel {$dll='tests/bin/Release/net10.0/PanelTests.dll';$arguments=@("$mod/build/thelastgame-dual-4f494ded87/results")}
                presenter {$dll='ui/tests/bin/Release/net10.0/PanelTests.dll'}
                action {$dll='actions/tests/bin/Release/net10.0/CombatChoiceTests.dll'}
            }
            $phase.Restart()
            & dotnet "$PSScriptRoot/$dll" @arguments | Tee-Object "$out/$suite-tests.txt" | Out-Host
            if($LASTEXITCODE){throw "$suite combat tests failed"}
            $report.SuiteSeconds[$suite]=[Math]::Round($phase.Elapsed.TotalSeconds,2)
        }
    }
    if($Tier -ne 'Fast'){
        if(!$Run){throw 'Specify the 0.10.1 lab with -Run'}
        $dir=Join-Path (Resolve-Path $Run).Path 'results'
        $prefix=$pin.SHA256.Substring(0,8)
        $proof=@(Get-ChildItem $dir -File -Filter "battle101-$prefix-*strike.json"|ForEach-Object {
            Get-Content -Raw -LiteralPath $_.FullName|ConvertFrom-Json
        }|Where-Object { $_.Core -ceq $pin.Core -and $_.Pilot -ceq $pin.SHA256 -and $_.Return -and $_.After }|Sort-Object { $_.Policy -eq 'bothstrike' } -Descending)
        if(!$proof){throw 'No completed battle for this exact multi-turn pilot'}
        & "$PSScriptRoot/Verify-Victory.ps1" -Run $Run -Core $pin.Core -Pilot $pin.SHA256 -FinalPair $proof[0].After -RequireBothHits
        $report.Encounter=$proof[0].Encounter
        $report.GameTiming=& "$PSScriptRoot/Measure-BattleRun.ps1" -Run $Run -Index $proof[0]
        if($Tier -eq 'Release'){
            & "$PSScriptRoot/Verify-Reconnect.ps1" -Run $Run -Pilot $pin.SHA256 -Core $pin.Core
            & "$mod/npc99/regression/Verify-J.ps1" -Run $Run -CandidateHash $pin.Core | Out-Host
            & "$mod/battle100/evidence/Check-Archives.ps1" -OutputFile "$out/prior-archives.json" | Out-Host
            $oldPair=Get-Content "$mod/build/battle-0.10.0-247fe3ff/paired-candidate.json" -Raw|ConvertFrom-Json
            if((Get-FileHash "$mod/build/battle-0.10.0-247fe3ff/HerosAdventureCoop.Diagnostics.dll").Hash -cne $oldPair.'HerosAdventureCoop.Diagnostics.dll' -or
               (Get-FileHash "$mod/battle100/companion/release/aa8dbb8f/HerosAdventureCoop.BattlePilot.dll").Hash -cne $oldPair.'HerosAdventureCoop.BattlePilot.dll'){
                throw 'Archived 0.10.0 battle pair differs'
            }
            $rec=Get-Content "$dir/battle101-release-reconnect.json" -Raw|ConvertFrom-Json
            $save=Get-Content "$dir/battle101-release-save.json" -Raw|ConvertFrom-Json
            & "$PSScriptRoot/qa/Verify-SavedReturn.ps1" -Run $Run -Index "$dir/battle101-release-save.json" | Out-Host
            $legacy=Get-Content "$dir/regression99-verdict.json" -Raw|ConvertFrom-Json
            if($save.Status -cne 'PASS' -or $save.Pilot -cne $pin.SHA256 -or $save.Core -cne $pin.Core -or
               $save.AfterBattle -ne $proof[0].After){
                throw 'Missing post-victory native save and fresh reload on both profiles'
            }
            foreach($side in 'Host','Join'){
                $loaded=Get-Content "$dir/npc99-$($save.After)-$side/readback.json" -Raw|ConvertFrom-Json
                $witness=$loaded.Battle.RegistryWitness
                if($null -eq $witness.BoundFighterPresent -or $witness.BoundFighterPresent -or
                   @($witness.PartyIds).Count -ne 1 -or $witness.PartyIds[0] -ne 100401){
                    throw "Temporary fighter cleanup is unverified in $side native Save0"
                }
            }
            if($rec.Pilot -cne $pin.SHA256 -or $rec.Status -cne 'PASS' -or $rec.ReplayedNativeActions -ne 0 -or
               $legacy.Status -cne 'PASS' -or $legacy.Candidate -cne $pin.Core -or (Get-Content "$dir/done.txt" -Raw).Trim() -cne 'finished'){
                throw 'Missing final-pin reconnect, native regression or process closure'
            }
        }
    }
    $report.Status='PASS'
}catch{$report.Error=$_.Exception.Message;throw}
finally{
    $report.BuildOrCacheCheckSeconds=$buildSeconds
    $report.TierElapsedSeconds=[Math]::Round($timer.Elapsed.TotalSeconds,2)
    $report | ConvertTo-Json -Depth 5|Set-Content "$out/result.json" -Encoding UTF8
    Write-Host "$($report.Status) $Tier $out"
}
