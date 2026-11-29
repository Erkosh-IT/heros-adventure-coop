param([ValidateSet('Fast','Integration','Release')][string]$Tier='Fast',[string]$Run)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
& "$PSScriptRoot/Build.ps1"
$build=Get-Content "$PSScriptRoot/bin/build.json" -Raw|ConvertFrom-Json
$out=[IO.Directory]::CreateDirectory("$mod/build/qa100/$([Guid]::NewGuid().ToString('N'))").FullName
$checks=[Collections.Generic.List[string]]::new()
$result=[ordered]@{Tier=$Tier;Candidate=$build.SHA256;Status='RUNNING';Passed=$checks}
try {
    foreach($project in 'protocol/tests/CombatTests.csproj','protocol/tests/runtime/RuntimeTests.csproj','actions/tests/DefenceTests.csproj'){
        $file=[IO.Path]::GetFileNameWithoutExtension($project)
        & dotnet run --project "$PSScriptRoot/$project" -c Release | Tee-Object -FilePath "$out/$file.log" | Out-Host
        if($LASTEXITCODE){throw "$file failed ($LASTEXITCODE)"}
        $checks.Add($file)
    }
    & "$PSScriptRoot/loadout/tests/Test-Codec.ps1" -ExpectedHash $build.SHA256 |
        Tee-Object -FilePath "$out/StarterLoadoutTests.log" | Out-Host
    $checks.Add('Native candidate combat loadout codec')
    $baseline=Get-Content "$mod/build/npc-0.9.9-b671df0d/build.json" -Raw|ConvertFrom-Json
    foreach($file in $baseline.Sources|Where-Object File -notin 'npc99/DiagnosticPlugin.cs','npc99/Build.ps1'){
        $row=@($build.Sources|Where-Object File -ceq $file.File)
        if($row.Count -ne 1 -or $row[0].SHA256 -cne $file.SHA256){throw "0.9.9 dependency changed: $($file.File)"}
    }
    $checks.Add('Unchanged roaming, dialogue, loot and stash source fingerprints')
    foreach($fixture in 'playable98/authority/tests/RepeatTests.csproj','withdrawal/wire-tests/WithdrawalWireTests.csproj'){
        $name=[IO.Path]::GetFileNameWithoutExtension($fixture)
        $argsForRun=@('run','--project',"$mod/$fixture",'-c','Release','--artifacts-path',"$PSScriptRoot/bin/regressions")
        if($name -eq 'RepeatTests'){$argsForRun+=@('--',"$out/transfers")}
        & dotnet @argsForRun | Tee-Object -FilePath "$out/$name.log" | Out-Host
        if($LASTEXITCODE){throw "$name failed ($LASTEXITCODE)"}
        $checks.Add($name)
    }
    if($Tier -ne 'Fast'){
        if(!$Run){throw 'Provide -Run with a dedicated completed two-client combat lab.'}
        & "$PSScriptRoot/Verify-Combat.ps1" -Run $Run -Candidate $build.SHA256 -Tier $Tier
        $checks.Add('Real two-client combat acceptance')
    }
    $result.Status='PASS'
} catch {
    $result.Status='FAIL'
    $result.Error=$_.Exception.Message
    throw
} finally {
    $result|ConvertTo-Json -Depth 5|Set-Content "$out/result.json" -Encoding UTF8
    Write-Host "$($result.Status) $Tier $out/result.json"
}
