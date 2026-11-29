param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$ExpectedSHA256)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
$c="$r/control"
if((Split-Path $r) -cne "$mod\build" -or (Test-Path "$r/results/events.txt") -or !(Test-Path "$r/funding-seed.json")){throw 'Expected fresh native-seeded disposable lab'}
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
if($wsb.Configuration.ClipboardRedirection -cne 'Disable' -or $wsb.Configuration.Networking -cne 'Disable' -or (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256){throw 'Unexpected guest isolation'}
$dll='HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash $Candidate).Hash -cne $ExpectedSHA256 -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $Candidate)).Version -ne [version]'0.9.8.0'){throw 'Unexpected candidate'}
$src="$c/Guest.ps1"
if((Get-FileHash $src).Hash -cne $lab.GuestSHA256){throw 'Unknown guest harness'}
$t=[IO.File]::ReadAllText($src)
function ReplaceOnce([string]$old,[string]$new){
    if([regex]::Matches($script:t,[regex]::Escape($old)).Count -ne 1){throw "Missing or ambiguous guest anchor: $old"}
    $script:t=$script:t.Replace($old,$new)
}
ReplaceOnce "'0.9.5.0'" "'0.9.8.0'"
$t=$t.Replace('0.9.5 deposit','0.9.8 playable stash')
ReplaceOnce '$stashPort=if($role -ceq ''Host''){32182}else{32183}' '$stashPort=32182'
ReplaceOnce '''[HostDeposit]'',"Enabled = $($role -ceq ''Host'')"' '''[HostDeposit]'',''Enabled = false'',''[JoinWithdrawal]'',''Enabled = false'',''[PlayableStash]'',''Enabled = true'''
ReplaceOnce '& "C:\HeroSmoke\Recovery-Guest.ps1" -Role Host -Tag ''000'' -Mode deploy' @'
    $qa=Get-Content 'C:\HeroSmoke\qa98.json' -Raw|ConvertFrom-Json
    $bot='HerosAdventureCoop.QA.StashActions.dll'
    if((Get-FileHash "C:\HeroSmoke\$bot").Hash -cne $qa.Adapter -or $qa.Candidate -cne $release.SHA256){throw 'Wrong QA or candidate'}
    $cut='HerosAdventureCoop.QA.StashCut.dll'
    if((Get-FileHash "C:\HeroSmoke\$cut").Hash -cne 'FC7755241B9740381D775D9B895CC675601C64E315EBBA2BCC84A527C81334BA'){throw 'Unexpected disposable cut observer'}
    Copy-Item "C:\HeroSmoke\$cut" "$root\Join\BepInEx\plugins\$cut"
    foreach($side in $roles){
        Copy-Item "C:\HeroSmoke\$bot" "$root\$side\BepInEx\plugins\$bot"
        if((Get-FileHash "$root\$side\BepInEx\plugins\$bot").Hash -cne $qa.Adapter){throw 'Wrong installed test adapter'}
    }
'@
ReplaceOnce "                    'op92' {" @'
                    'op92' {
                        if($part[2] -ceq 'waitready'){
                            & "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File 'C:\HeroSmoke\Guest-Action98.ps1' -Tag $id -Role $role
                            if($LASTEXITCODE){throw "Stash test action failed $id $role"}
                            break
                        }
'@
$tokens=$null;$errors=$null
[void][Management.Automation.Language.Parser]::ParseInput($t,[ref]$tokens,[ref]$errors);if($errors.Count){throw $errors[0]}
[IO.File]::WriteAllText($src,$t,[Text.UTF8Encoding]::new($true))
$qa='HerosAdventureCoop.QA.StashActions.dll'
$adapter=(Get-FileHash "$PSScriptRoot/bin/$qa").Hash
Copy-Item -LiteralPath "$PSScriptRoot/bin/$qa","$PSScriptRoot/bin/HerosAdventureCoop.QA.StashCut.dll","$PSScriptRoot/Guest-Map98.ps1","$PSScriptRoot/Guest-Action98.ps1","$PSScriptRoot/Send-Action98.ps1" -Destination $c
Copy-Item -LiteralPath $Candidate -Destination "$r/release/$dll" -Force
@{Candidate=$ExpectedSHA256;Adapter=$adapter}|ConvertTo-Json|Set-Content "$c/qa98.json" -Encoding ASCII
$char=Get-Content "$c/character-release.json" -Raw|ConvertFrom-Json
$char.SHA256=$ExpectedSHA256
$char|ConvertTo-Json|Set-Content "$c/character-release.json"
$lab.Candidate=$ExpectedSHA256;$lab.GuestSHA256=(Get-FileHash $src).Hash
$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json"
"Staged $r"
