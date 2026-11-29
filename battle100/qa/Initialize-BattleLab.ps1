param([Parameter(Mandatory)][string]$Candidate,[Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,[switch]$PrepareOnly)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if((Get-FileHash $Candidate).Hash -cne $CandidateHash -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $Candidate)).Version -ne [version]'0.10.0.0'){throw 'Unexpected candidate identity'}
$base='2AB25EAD6AFC7D0391264BA7C8407EE23AED9553B1453703C15CD022BD1CAAC4'
$r=& "$mod/playable98/qa/Prepare-Lab.ps1"
$null=& "$mod/playable98/qa/Stage-Lab.ps1" -Run $r -Candidate "$mod/build/playable-0.9.8-2ab25ead/HerosAdventureCoop.Diagnostics.dll" -ExpectedSHA256 $base
$c="$r/control";$dir=[IO.Directory]::CreateDirectory("$c/npc99").FullName
$dll='HerosAdventureCoop.Diagnostics.dll';$bot='HerosAdventureCoop.QA.StashActions.dll';$observer='HerosAdventureCoop.QA.NpcActions.dll'
& "$PSScriptRoot/Build-Harness.ps1"|Out-Host
Copy-Item $Candidate "$dir/$dll"
Copy-Item "$PSScriptRoot/bin/$bot","$PSScriptRoot/bin/$observer" -Destination $dir
Copy-Item "$PSScriptRoot/gen/Guest-Npc99.ps1","$PSScriptRoot/Guest-InspectTransport.ps1","$PSScriptRoot/Guest-AdvanceDefeat.ps1" -Destination $c
Copy-Item "$c/qa98.json" "$c/base-qa98.json"
$cfg=@{Candidate=$CandidateHash;Previous=$base;Adapter=(Get-FileHash "$dir/$bot").Hash;Observer=(Get-FileHash "$dir/$observer").Hash}
foreach($name in 'npc99.json','qa98.json',"battle100-stage-$CandidateHash.json"){$cfg|ConvertTo-Json|Set-Content "$c/$name" -Encoding ASCII}
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
$guest="$c/Guest.ps1";if((Get-FileHash $guest).Hash -cne $lab.GuestSHA256){throw 'Unexpected donor harness'}
$t=[IO.File]::ReadAllText($guest)
function ReplaceOnce($from,$to){
 if([regex]::Matches($script:t,[regex]::Escape($from)).Count -ne 1){throw "Donor contract changed: $from"}
 $script:t=$script:t.Replace($from,$to)
}
ReplaceOnce "Get-Content 'C:\HeroSmoke\qa98.json'" "Get-Content 'C:\HeroSmoke\base-qa98.json'"
ReplaceOnce '    Copy-Item "C:\HeroSmoke\$cut" "$root\Join\BepInEx\plugins\$cut"' '    # No cut observer in battle QA.'
ReplaceOnce '    Start-Service seclogon' @'
    & 'C:\HeroSmoke\Guest-Npc99.ps1' -Role Host -Tag 000 -Action install
    Note 'Battle candidate and both QA roles verified before first game launch'
    Start-Service seclogon
'@
ReplaceOnce "                    'op92' {" @'
                    'npc99' {
                        & "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File 'C:\HeroSmoke\Guest-Npc99.ps1' -Role $role -Tag $id -Action $part[2]
                        if($LASTEXITCODE){throw "Battle QA failed $role $id $($part[2])"}
                    }
                    'op92' {
'@
$tokens=$null;$errors=$null
[void][Management.Automation.Language.Parser]::ParseInput($t,[ref]$tokens,[ref]$errors);if($errors.Count){throw $errors[0]}
[IO.File]::WriteAllText($guest,$t,[Text.UTF8Encoding]::new($true))
$lab.GuestSHA256=(Get-FileHash $guest).Hash;$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json"
if(!$PrepareOnly){& "$PSScriptRoot/Start-BattleLab.ps1" -Run $r -CandidateHash $CandidateHash|Out-Host}
$r
