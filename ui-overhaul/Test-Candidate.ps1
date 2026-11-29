param([ValidateSet('Fast','Integration','Release')]$Tier='Fast',[string]$Run)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$out="$mod/build/ui-overhaul"
if($Tier -ne 'Fast'){
    if(!$Run -or !(Test-Path "$PSScriptRoot/qa/Verify-Integration.ps1")){throw 'A captured two-client run and its UI evidence verifier are required'}
    & "$PSScriptRoot/qa/Verify-Integration.ps1" -Run $Run
    if($Tier -eq 'Release'){
        $release=[IO.Directory]::CreateDirectory("$out/release-qa/$([Guid]::NewGuid().ToString('N'))").FullName
        & "$mod/battle102/qa/Verify-Archives102.ps1" -OutputDirectory $release *> "$release/archives.log"
        $files=@{
            'battle-0.10.3-d9cc7369/HerosAdventureCoop.BattlePilot.dll'='D9CC7369B3602E8C04D2D35DA09CCD2559BDE7B3750E6D2A708AB6E0C3FAAF52'
            'battle-0.10.4-2857fc8e/HerosAdventureCoop.BattlePilot.dll'='2857FC8E3ED15E996AFD1D1EFA994EFB1619C3F37865BCFEE530C3C2339918A1'
            'battle-0.10.4-2857fc8e/source.zip'='B159988B52106253E7927C4B22A7767392E6B924390D619099AB04559DABF8C9'
            'battle-0.10.4-2857fc8e/build.json'='CC0A4A3405E8CAB119EEB36A0B0944BFFD6DB66E9766DB12098F7F74707B50DC'
            'qa104/ed9f78a93bc6450e8366d158f94fbcec/result.json'='D48337DFA033F4E33BA8943BD09367071949E257859073032DC8EBB8F0EB8FA3'
        }
        foreach($file in $files.Keys){if((Get-FileHash "$mod/build/$file").Hash -cne $files[$file]){throw "Release archive changed: $file"}}
        $null=& "$PSScriptRoot/integration/Build-Views.ps1" -OutputDirectory "$release/reproduction" -IncludePlugin
        $pins=Get-Content "$Run/control/ui-pins.json" -Raw|ConvertFrom-Json
        foreach($dll in 'HerosAdventureCoop.Views.dll','HerosAdventureCoop.GameUi.dll'){
            if((Get-FileHash "$release/reproduction/$dll").Hash -cne $pins.$dll){throw "Game-tested bytes differ from source: $dll"}
        }
        & dotnet run -c Release --project "$mod/battle104/release/CombatRegressions.csproj" *> "$release/combat.log"
        if($LASTEXITCODE){throw "Combat regressions failed: $release/combat.log"}
        [pscustomobject]@{Status='PASS';Tier='Release';Integration=$Run;Pins=$pins;BaselineVerification=$files}|ConvertTo-Json -Depth 4|Tee-Object "$release/result.json"
    }
    return
}
$log="$out/fast.log"
& dotnet run -c Release --project "$PSScriptRoot/tests/PresentationTests.csproj" *> $log
if($LASTEXITCODE){throw "Presentation tests failed: $log"}
$pins=foreach($name in 'candidate','repeat'){
    & "$PSScriptRoot/integration/Build-Views.ps1" -OutputDirectory "$out/$name" -IncludePlugin
}
if($pins.Count -ne 4 -or $pins[0] -cne $pins[2] -or $pins[1] -cne $pins[3]){throw "Candidate reproduction mismatch: $pins"}
[pscustomobject]@{Views=$pins[0];GameUi=$pins[1];Presentation=[string](Get-Content $log -Tail 1)} | ConvertTo-Json | Tee-Object "$out/fast.json"
