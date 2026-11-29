param([Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if(Get-Process WindowsSandboxClient,WindowsSandboxRemoteSession,vmmemWindowsSandbox -ErrorAction SilentlyContinue){throw 'An existing Sandbox is running'}
$base='2AB25EAD6AFC7D0391264BA7C8407EE23AED9553B1453703C15CD022BD1CAAC4'
$r=& "$mod/playable98/qa/Prepare-Lab.ps1"
$null=& "$mod/playable98/qa/Stage-Lab.ps1" -Run $r -Candidate "$mod/build/playable-0.9.8-2ab25ead/HerosAdventureCoop.Diagnostics.dll" -ExpectedSHA256 $base
$c="$r/control"
& "$PSScriptRoot/Stage-Observers.ps1" -Run $r -Candidate "$mod/npc99/bin/HerosAdventureCoop.Diagnostics.dll" -CandidateHash $CandidateHash|Out-Host
$src="$c/Guest.ps1";$t=[IO.File]::ReadAllText($src)
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
if((Get-FileHash $src).Hash -cne $lab.GuestSHA256){throw 'Unknown native harness'}
$anchor="                    'op92' {"
if([regex]::Matches($t,[regex]::Escape($anchor)).Count -ne 1){throw 'Missing action dispatch'}
$t=$t.Replace('    Copy-Item "C:\HeroSmoke\$cut" "$root\Join\BepInEx\plugins\$cut"','    # No process-cut observer in dialogue fixture.')
$block=@"
                    'npc99' {
                        & "`$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File 'C:\HeroSmoke\Guest-Npc99.ps1' -Role `$role -Tag `$id -Action `$part[2]
                        if(`$LASTEXITCODE){throw "NPC action failed `$role `$id `$(`$part[2])"}
                    }
"@
$t=$t.Replace($anchor,$block+[environment]::NewLine+$anchor)
[IO.File]::WriteAllText($src,$t,[Text.UTF8Encoding]::new($true))
$lab.GuestSHA256=(Get-FileHash $src).Hash;$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json"
[xml]$xml=Get-Content "$r/Dual.wsb" -Raw
if($xml.Configuration.Networking -cne 'Disable' -or $xml.Configuration.ClipboardRedirection -cne 'Disable' -or (Get-FileHash "$r/Dual.wsb").Hash -cne $lab.WSBSHA256){throw 'Isolation mismatch'}
$launcher=Start-Process "$env:WINDIR/System32/WindowsSandbox.exe" -WindowStyle Hidden -ArgumentList ('"'+$r+'\Dual.wsb"') -PassThru
$end=[datetime]::UtcNow.AddMinutes(10)
while(!(Test-Path "$r/results/events.txt") -or !(Select-String -LiteralPath "$r/results/events.txt" -Pattern 'Join wrapper=' -Quiet)){
 if([datetime]::UtcNow -gt $end){throw "Guest startup failed $r"};Start-Sleep 2}
& "$mod/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load|Out-Host
& "$PSScriptRoot/Send99.ps1" -Run $r -Lines 'Host close,Join close,Host npc99 install' -Wait|Out-Host
Copy-Item -LiteralPath "$c/next-qa98.json" -Destination "$c/qa98.json" -Force
& "$PSScriptRoot/Send99.ps1" -Run $r -Lines 'Host restart,Join restart' -Wait|Out-Host
& "$mod/playable98/qa/Step-Lab.ps1" -Run $r -HostAction load -JoinAction load|Out-Host
$r
