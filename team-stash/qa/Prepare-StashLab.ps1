param([Parameter(Mandatory)][string]$Candidate)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$oldPin='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
$oldScope='TheLastGame GSE 0.9.3 disposable personal loot'
$scope='TheLastGame GSE 0.9.4 disposable team stash'
$source=(Resolve-Path -LiteralPath $Candidate).Path
if([Reflection.AssemblyName]::GetAssemblyName($source).Version -ne [version]'0.9.4.0'){throw 'Expected 0.9.4 plugin'}
$pin=(Get-FileHash $source).Hash
$r=& "$mod/personal-loot/qa/Prepare-Personal.ps1"
$r=(Resolve-Path -LiteralPath $r).Path
$c="$r/control";$name='HerosAdventureCoop.Diagnostics.dll'
if((Get-FileHash "$r/release/$name").Hash -cne $oldPin){throw 'Unexpected source template'}
function ReadFile($p){[IO.File]::ReadAllText($p)}
function WriteFile($p,$s){[IO.File]::WriteAllText($p,$s,[Text.UTF8Encoding]::new($true))}
$lab=Get-Content "$c/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne $oldScope -or $lab.Candidate -cne $oldPin){throw 'Unexpected template identity'}
$release=Get-Content "$c/character-release.json" -Raw|ConvertFrom-Json
$release.SHA256=$pin;$release|ConvertTo-Json|Set-Content "$c/character-release.json" -Encoding UTF8
Copy-Item -LiteralPath $source -Destination "$r/release/$name" -Force
$guest=(ReadFile "$c/Guest.ps1").Replace('0.9.3.0','0.9.4.0').Replace('0.9.3 personal loot','0.9.4 team stash')
$needle='"SessionToken = $token")'
$cfg='"SessionToken = $token",''[TeamStash]'',''Enabled = true'',"CampaignId = $campaign","Port = $stashPort","CreateIfMissing = $createStash")'
if(!$guest.Contains($needle)){throw 'Unexpected role configuration'}
$guest=$guest.Replace($needle,$cfg).Replace("        @('[RemoteVisual]'",@'
        $campaign=(Get-Content 'C:\HeroSmoke\campaign.txt' -Raw).Trim()
        $stashPort=if($role -ceq 'Host'){32182}else{32183}
        $createStash=if($role -ceq 'Host'){'true'}else{'false'}
        @('[RemoteVisual]'
'@)
WriteFile "$c/Guest.ps1" $guest
WriteFile "$c/Loot-Guest.ps1" ((ReadFile "$c/Recovery-Guest.ps1").Replace($oldScope,$scope))
WriteFile "$c/ForestExit-Guest.ps1" ((ReadFile "$c/ForestExit-Guest.ps1").Replace($oldPin,$pin))
Copy-Item "$PSScriptRoot/Stash-Guest.ps1" "$c/Recovery-Guest.ps1" -Force
Copy-Item "$PSScriptRoot/Stash-Relay.ps1" $c
$campaign=[guid]::NewGuid().ToString('D')
$campaign|Set-Content "$c/campaign.txt" -Encoding ascii
$lab.Scope=$scope;$lab.Candidate=$pin;$lab.GuestSHA256=(Get-FileHash "$c/Guest.ps1").Hash
$lab|ConvertTo-Json|Set-Content "$c/recovery-lab.json" -Encoding UTF8
$replay=[IO.Directory]::CreateDirectory("$r/verifiers").FullName
foreach($tool in 'Drive-PersonalObject','Drive-PersonalMaps','Verify-PersonalLoot','Verify-PersonalAnimation','Verify-PersonalMaps','Test-PersonalAsymmetricReload','Verify-PersonalAsymmetricReload'){
    $s=(ReadFile "$mod/personal-loot/qa/$tool.ps1").Replace($oldScope,$scope).Replace($oldPin,$pin).Replace("'0.9.3'","'0.9.4'").Replace('$PSScriptRoot/../../','$PSScriptRoot/../../../')
    WriteFile "$replay/$tool.ps1" $s
}
$wsb=[xml](ReadFile "$r/Dual.wsb")
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable' -or
    $wsb.Configuration.ProtectedClient -cne 'Enable' -or
    @($wsb.Configuration.MappedFolders.MappedFolder|Where-Object ReadOnly -eq 'false').Count -ne 1 -or
    @($wsb.Configuration.MappedFolders.MappedFolder|Where-Object {$_.ReadOnly -eq 'false' -and $_.SandboxFolder -ceq 'C:\HeroResults'}).Count -ne 1){throw 'Isolation mismatch'}
if((Get-FileHash "$r/release/$name").Hash -cne $pin){throw 'Candidate copy mismatch'}
$r

