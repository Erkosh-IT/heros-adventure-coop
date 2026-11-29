[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$CandidateHash,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$AdapterHash,
      [ValidatePattern('^[A-F0-9]{64}$')][string]$FromHash='6D9B801BC078B32008B6F23D680AF59C7B89E8576D9E59AA29511026DA7C6611',
      [ValidateSet('Plan','Apply')][string]$Action='Plan')
$ErrorActionPreference='Stop'
$env:PSModulePath=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\Modules'
$dev=Split-Path $PSScriptRoot
$mod=Split-Path $dev
$root='C:\HeroDual'
$control="$root\Control"
$dll='HerosAdventureCoop.Diagnostics.dll'
$bot='HerosAdventureCoop.QA.StashActions.dll'
$seed="$mod\build\thelastgame-dual-d56e106c2c\results\predeposit-seed"
$expectedSeed='DD220DA07E25553919E616CB3120557F226C8849F9D929284BC333A12171B987'
function Pin($p,$expected){if((Get-FileHash -LiteralPath $p).Hash -cne $expected){throw "Fingerprint mismatch: $p"}}
function Plain($p){
    for($target=[IO.Path]::GetFullPath($p);$target;$target=Split-Path -Parent $target){
        if((Test-Path -LiteralPath $target) -and ((Get-Item -LiteralPath $target -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Linked path: $target"}
    }
}
function Access($p,$readers,$writer){
    $dir=(Get-Item -LiteralPath $p).PSIsContainer
    $acl=if($dir){[Security.AccessControl.DirectorySecurity]::new()}else{[Security.AccessControl.FileSecurity]::new()}
    $acl.SetAccessRuleProtection($true,$false)
    $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
    foreach($s in @('S-1-5-32-544','S-1-5-18')+@($readers)+@($writer)){
        if(!$s){continue}
        $rights=if($s -eq $writer){'Modify'}elseif($s -in 'S-1-5-32-544','S-1-5-18'){'FullControl'}else{'ReadAndExecute'}
        $inherit=if($dir){'ContainerInherit,ObjectInherit'}else{'None'}
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($s),$rights,$inherit,'None','Allow'))
    }
    Set-Acl -LiteralPath $p -AclObject $acl
}
Pin "$dev\bin\$dll" $CandidateHash
Pin "$PSScriptRoot\$bot" $AdapterHash
Pin "$seed\manifest.json" $expectedSeed
$members=(Get-Content "$seed\manifest.json" -Raw|ConvertFrom-Json).Members
if($members.Count -ne 32){throw 'Incomplete seed'}
foreach($m in $members){
    if($m.Role -cnotin 'Host','Join' -or $m.File -cnotmatch '^SaveObject\w+\.save$'){throw 'Unexpected seed member'}
    Pin "$seed\$($m.Role)\Save0\$($m.File)" $m.SHA256
}
if($Action -eq 'Plan'){
    "Replace only the two role plugin/config files, install the QA adapter and role worker, stage the 32 checked test save members and create a new independent campaign. Preserve prior files under protected Control. Existing profiles and firewall rules are reused."
    return
}
if(-not [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Administrative staging requires UAC'}
$record="$control\deployment.json"; Plain $record
$lab=Get-Content $record -Raw|ConvertFrom-Json
if(!$lab.Ready -or $lab.Schema -cne 'hero-desktop-097' -or $lab.Plugin -cne $FromHash){throw 'Unexpected active deployment'}
$roles=@('Host','Join');$sids=@($lab.Host,$lab.Join)
$identity=Get-Content "$(Split-Path $mod)\identity.json" -Raw|ConvertFrom-Json
foreach($role in $roles){
    $game="$root\$role";$be="$game\BepInEx"
    $roleUser=Get-LocalUser -Name "Hero$role"
    if(!$roleUser.Enabled -or $roleUser.SID.Value -cne $lab.$role -or $lab.$role -in @(Get-LocalGroupMember -SID 'S-1-5-32-544').SID.Value){throw 'Unexpected role'}
    if(Get-CimInstance Win32_Process -Filter "Name='Wulin.exe'"|Where-Object ExecutablePath -ieq "$game\Wulin.exe"){throw "Close the $role test game first"}
    foreach($p in "$be\plugins\$dll","$be\plugins\$bot","$be\config\local.herosadventure.coop.diagnostics.cfg","$be\coop-stash-v098"){Plain $p}
    foreach($i in $identity.Hashes){Pin "$game\$($i.File)" $i.SHA256}
    Pin "$game\Wulin_Data\Plugins\x86_64\steam_api64.dll" '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'
    Pin "$be\plugins\$dll" $FromHash
    Pin "$control\Verify-DesktopPolicy.ps1" '6794B11F77FAC14B4188317D6CC16AF5F41D01E5001CB66306D3DB3DB10E0AB6'
    $answer=& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$control\Verify-DesktopPolicy.ps1" -NetworkPolicyOnly -DeploymentId $lab.Id -GameRoot $game -Role $role
    if($LASTEXITCODE -or $answer -cne 'HERO_DESKTOP_NETWORK_FILTERS_OK'){throw "Effective policy unavailable for $role"}
}
$campaign=[guid]::NewGuid()
$backup="$control\before-playable98-$($campaign.ToString('N'))"
[void](New-Item -ItemType Directory -Path $backup)
Access $backup @() ''
$undo=[Collections.Generic.List[object]]::new()
# Stage and replace files from admin-only scratch. Never truncate role-writable files as administrator.
function Put($source,$dest){
    Plain $dest
    $old=$null
    if(Test-Path -LiteralPath $dest){$old="$backup\old-$($undo.Count)";[IO.File]::Copy($dest,$old)}
    $stage="$backup\pending-$($undo.Count)"
    [IO.File]::Copy($source,$stage)
    if($old){[IO.File]::Replace($stage,$dest,[Management.Automation.Language.NullString]::Value)}
    else{[IO.File]::Move($stage,$dest)}
    $undo.Add([pscustomobject]@{Destination=$dest;Original=$old})
}
function WriteRecord($ready,$pin){
    $lab.Ready=$ready;$lab.Plugin=$pin
    $stage="$backup\record-$([guid]::NewGuid().ToString('N')).json"
    [IO.File]::WriteAllText($stage,($lab|ConvertTo-Json -Depth 5))
    [IO.File]::Replace($stage,$record,[Management.Automation.Language.NullString]::Value)
}
$qaDir="$control\Playable98";Plain $qaDir
try{
    WriteRecord $false $FromHash
    if(!(Test-Path $qaDir)){[void](New-Item -ItemType Directory -Path $qaDir);Access $qaDir $sids ''}
    foreach($file in @("$PSScriptRoot\RoleWorker.ps1","$dev\qa\Send-Action98.ps1")){
        $dest=Join-Path $qaDir ([IO.Path]::GetFileName($file));Put $file $dest;Access $dest $sids ''
    }
    $targetSeed="$qaDir\seed"
    if(!(Test-Path $targetSeed)){
        foreach($side in $roles){[void][IO.Directory]::CreateDirectory("$targetSeed\$side")}
        Copy-Item -LiteralPath "$seed\manifest.json" -Destination $targetSeed
        foreach($m in $members){[IO.File]::Copy("$seed\$($m.Role)\Save0\$($m.File)","$targetSeed\$($m.Role)\$($m.File)")}
    }
    Pin "$targetSeed\manifest.json" $expectedSeed
    foreach($m in $members){Plain "$targetSeed\$($m.Role)\$($m.File)";Pin "$targetSeed\$($m.Role)\$($m.File)" $m.SHA256}
    $manifest="$backup\qa98.json"
    [IO.File]::WriteAllText($manifest,(@{Candidate=$CandidateHash;Adapter=$AdapterHash;Campaign=$campaign.ToString('D')}|ConvertTo-Json))
    Put $manifest "$control\qa98.json";Access "$control\qa98.json" $sids ''
    foreach($role in $roles){
        $be="$root\$role\BepInEx";$sid=$lab.$role
        $cfg="$be\config\local.herosadventure.coop.diagnostics.cfg"
        $settings=[IO.File]::ReadAllText($cfg)
        if([regex]::Matches($settings,'(?m)^CampaignId\s*=').Count -ne 1){throw 'Invalid role config'}
        $settings=[regex]::Replace($settings,'(?m)^CampaignId\s*=[^\r\n]*','CampaignId = '+$campaign.ToString('D'))
        if($settings -notmatch '(?m)^\[PlayableStash\]'){ $settings += "`r`n[PlayableStash]`r`nEnabled = true`r`n" }
        $cfgSrc="$backup\new-$role.cfg";[IO.File]::WriteAllText($cfgSrc,$settings)
        Put $cfgSrc $cfg
        Put "$dev\bin\$dll" "$be\plugins\$dll";Access "$be\plugins\$dll" @($sid) ''
        Put "$PSScriptRoot\$bot" "$be\plugins\$bot";Access "$be\plugins\$bot" @($sid) ''
        $store="$be\coop-stash-v098"
        if(!(Test-Path -LiteralPath $store)){[void](New-Item -ItemType Directory -Path $store);Access $store @() $sid}
        Pin "$be\plugins\$dll" $CandidateHash;Pin "$be\plugins\$bot" $AdapterHash
    }
    WriteRecord $true $CandidateHash
    $undo | ConvertTo-Json -Depth 3 | Set-Content "$backup\files.json" -Encoding UTF8
    "Staged $CandidateHash and new campaign $campaign. Rollback source files retained at $backup"
} catch {
    for($i=$undo.Count-1;$i -ge 0;$i--){
        $u=$undo[$i]
        if($u.Original){[IO.File]::Replace($u.Original,$u.Destination,[Management.Automation.Language.NullString]::Value)}
        else{[IO.File]::Delete($u.Destination)}
    }
    WriteRecord $true $FromHash
    throw
}
