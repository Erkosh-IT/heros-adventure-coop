[CmdletBinding()]
param([ValidateSet('Plan','CheckInputs','Apply','Resume','Finish','Repin','Rollback')][string]$Action='Plan',
      [ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$CandidateHash,
      [pscredential]$HostCredential,[pscredential]$JoinCredential,
      [ValidatePattern('^[a-f0-9]{32}$')][string]$ResumeDeploymentId,
      [ValidatePattern('^S-1-5-21-(\d+-){3}\d+$')][string]$ResumeHostSid,
      [ValidatePattern('^S-1-5-21-(\d+-){3}\d+$')][string]$ResumeJoinSid)
$ErrorActionPreference='Stop'
$env:PSModulePath=[IO.Path]::Combine([Environment]::SystemDirectory,'WindowsPowerShell','v1.0','Modules')
. "$PSScriptRoot\DesktopLoader.Common.ps1"
$root='C:\HeroDual'
$control="$root\Control"
$record="$control\deployment.json"
$admin='S-1-5-32-544'
$system='S-1-5-18'
$dll='HerosAdventureCoop.Diagnostics.dll'
$roles='Host','Join'
$ranges=@('0.0.0.0-127.0.0.0','127.0.0.2-255.255.255.255','::-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff')
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$project=Split-Path $mod
$template="$project\test-install"
$sourceList="$mod\build\thelastgame-dual-23c736ab09\control\files.json"
$candidate="$PSScriptRoot\..\desktop-build\bin\$dll"
$policyPin='6794B11F77FAC14B4188317D6CC16AF5F41D01E5001CB66306D3DB3DB10E0AB6'
$previousPolicy='3FD5C46A89D65AAD5EA53DCB6A402F591B0566D8D2A98174EDDAD86919884A51'
$previousCandidate='837036A26BD872C4F7B72004C78C5FA201D641AE488AA78C377AF535752C434A'
$revisedCandidate='6D9B801BC078B32008B6F23D680AF59C7B89E8576D9E59AA29511026DA7C6611'
function Pin($path,$sha) { if ((Get-FileHash -LiteralPath $path).Hash -ine $sha) {throw "Hash mismatch: $path"} }
function NormalPath($path) {
    $p=[IO.Path]::GetFullPath($path)
    while ($p) {
        if ((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw "Linked path $p"}
        $p=Split-Path -Parent $p
    }
}
function Sid($s) { [Security.Principal.SecurityIdentifier]::new([string]$s) }
function Protect($path,[string[]]$readers=@(),[string]$writer='') {
    $isDirectory=(Get-Item -LiteralPath $path).PSIsContainer
    $acl=if($isDirectory){New-Object Security.AccessControl.DirectorySecurity}else{New-Object Security.AccessControl.FileSecurity}
    $acl.SetAccessRuleProtection($true,$false)
    $acl.SetOwner((Sid $admin))
    $inherit=if($isDirectory){'ContainerInherit,ObjectInherit'}else{'None'}
    foreach($s in (@($admin,$system)+@($readers)+@($writer) | Where-Object {$_} | Select-Object -Unique)) {
        $rights=if($s -in $admin,$system){'FullControl'}elseif($s -eq $writer){'Modify'}else{'ReadAndExecute'}
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new((Sid $s),$rights,$inherit,'None','Allow'))
    }
    Set-Acl -LiteralPath $path -AclObject $acl
}
function Save-Record {
    $tmp="$record.new"
    if(Test-Path -LiteralPath $tmp){throw 'Unexpected pending admin record'}
    [IO.File]::WriteAllText($tmp,($lab|ConvertTo-Json -Depth 4))
    Protect $tmp -readers @($lab.Host,$lab.Join)
    if(Test-Path -LiteralPath $record){[IO.File]::Replace($tmp,$record,[Management.Automation.Language.NullString]::Value)}else{[IO.File]::Move($tmp,$record)}
    # ReplaceFile preserves the destination DACL. Publish the updated role read grants.
    Protect $record -readers @($lab.Host,$lab.Join)
}
function Assert-Admin {
    if (![Environment]::Is64BitProcess -or $PSVersionTable.PSEdition -ne 'Desktop' -or
        ![Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Use elevated 64-bit Windows PowerShell for the requested host operation.'
    }
}
function Get-RuleName($role,$bin) { "HeroDual-$($lab.Id)-$role-$bin-Outbound" }
function Owned-User($role) {
    $u=Get-LocalUser -Name "Hero$role" -ErrorAction SilentlyContinue
    if($u -and ($u.Description -cne "HeroDual/$($lab.Id)/$role" -or ($lab.$role -and $u.SID.Value -ne $lab.$role))){throw "Unowned account Hero$role"}
    $u
}
function Read-Template {
    Pin $sourceList '3B7C968FA34A95FB4B55162A22C15111BD311BEC372A0F04D4140B354FC2A9A3'
    $files=Get-Content -LiteralPath $sourceList -Raw|ConvertFrom-Json
    if($files.Count -ne 436){throw 'Incomplete template manifest'}
    foreach($f in $files) {
        $p=[IO.Path]::GetFullPath("$template\$($f.File)")
        if(!$p.StartsWith("$template\",[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid template member'}
        NormalPath $p
        Pin $p $f.SHA256
    }
    $files
}
function Verify-Inputs {
    if(!$CandidateHash){throw 'Supply the independently reviewed desktop candidate SHA-256'}
    NormalPath $candidate
    Pin $candidate $CandidateHash
    Pin "$PSScriptRoot\Verify-DesktopPolicy.ps1" $policyPin
    $build=Get-Content -LiteralPath (Join-Path (Split-Path $candidate) 'build.json') -Raw|ConvertFrom-Json
    if($build.Target -cne 'desktop' -or $build.Version -cne '0.9.7.0' -or $build.SHA256 -ine $CandidateHash -or
        $build.VerifierSHA256 -cne $policyPin -or $build.BaseSHA256 -cne '8F46D67A287B214041BDA8CC3CC4A03F0906C05C83FFABB7BE6E10747FF2E8C6'){
        throw 'Desktop DLL metadata does not match the pinned verifier and base.'
    }
}
function Assert-Protected($path){
    NormalPath $path
    $acl=Get-Acl -LiteralPath $path
    if($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $admin,$system){throw "Unowned lab path $path"}
    $writes=[Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
    foreach($ace in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($ace.IdentityReference.Value -notin $admin,$system -and $ace.AccessControlType -eq 'Allow' -and ($ace.FileSystemRights -band $writes)){throw "Untrusted writable lab path $path"}
    }
}
function Config-Lines($role,$token,$campaign){
    $bootstrap=($role -eq 'Host').ToString().ToLowerInvariant()
    @('[Network]',"Mode = $role",'IPv4 = 127.0.0.1','Port = 32181',"SessionToken = $token",'','[TeamStash]',
      'Enabled = true',"CampaignId = $campaign",'Port = 32182',"CreateIfMissing = $bootstrap",'ShowDisplay = true','',
      '[HostDeposit]',"Enabled = $bootstrap",'','[JoinWithdrawal]','Enabled = true','',
      '[RemoteVisual]','Enabled = false','','[RemoteCharacter]','DebugDiamond = false','Diagnostics = false')
}
function Confirm-GameCopy($role,$sid,$files,$installedHash){
    $game="$root\$role"
    foreach($p in $game,"$game\Wulin.exe","$game\UnityCrashHandler64.exe","$game\BepInEx","$game\BepInEx\plugins","$game\BepInEx\plugins\$dll","$game\BepInEx\config"){Assert-Protected $p}
    $expected=@{}
    foreach($f in $files){$expected[$f.File]=$f.SHA256}
    $coreCfg='BepInEx\config\BepInEx.cfg'
    $localLoaderHash=Get-BytesHash (Get-ConfigBytes "$template\$coreCfg")
    $expected["BepInEx\plugins\$dll"]=$installedHash
    $config='BepInEx\config\local.herosadventure.coop.diagnostics.cfg'
    $expected[$config]=''
    $expected['BepInEx\LogOutput.log']=''
    $dirs=@{}
    foreach($entry in $expected.Keys){
        $parent=Split-Path $entry -Parent
        while($parent){$dirs[$parent]=1;$parent=Split-Path $parent -Parent}
    }
    foreach($name in 'cache','interop','dummy','coop-diagnostics','coop-stash-deposit-v1','coop-withdrawal-v1'){$dirs["BepInEx\$name"]=1}
    $dirs['BepInEx\patchers']=1
    $pending=[Collections.Generic.Stack[string]]::new()
    $pending.Push($game)
    while($pending.Count){
        foreach($f in (Get-ChildItem -LiteralPath $pending.Pop() -Force)){
            $rel=$f.FullName.Substring($game.Length+1)
            if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Linked role entry $rel"}
            if($f.PSIsContainer){
                if(!$dirs.ContainsKey($rel)){throw "Unrecognized role directory $rel"}
                $pending.Push($f.FullName)
            }else{
                if(!$expected.ContainsKey($rel)){throw "Unrecognized role member $rel"}
                if($rel -ieq $coreCfg){
                    if((Get-FileHash -LiteralPath $f.FullName).Hash -cnotin $expected[$rel],$localLoaderHash){throw 'Unexpected staged loader config'}
                }elseif($expected[$rel]){Pin $f.FullName $expected[$rel]}
                $expected.Remove($rel)
            }
        }
    }
    if($expected.Count -or (Get-Item -LiteralPath "$game\BepInEx\LogOutput.log").Length){throw 'Role copy incomplete or previously launched'}
    $acl=Get-Acl -LiteralPath "$game\$config"
    if($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $admin,$system){throw 'Unexpected config owner'}
    foreach($ace in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($ace.AccessControlType -eq 'Allow' -and $ace.IdentityReference.Value -notin $admin,$system,$sid){throw 'Config is accessible outside this role'}
    }
}
function Replace-PinnedFile($source,$target,$temporary,$before,$after){
    Assert-Protected $target
    $actual=(Get-FileHash -LiteralPath $target).Hash
    if($actual -ceq $after){return}
    if($actual -cne $before){throw 'Changed target during desktop policy migration'}
    if(Test-Path -LiteralPath $temporary){Assert-Protected $temporary}else{[IO.File]::Copy($source,$temporary,$false)}
    Pin $temporary $after
    [IO.File]::Replace($temporary,$target,[Management.Automation.Language.NullString]::Value)
    Assert-Protected $target
    Pin $target $after
}
function Invoke-PolicyProbe($role,$credential){
    $p=[Diagnostics.ProcessStartInfo]::new()
    $p.FileName=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $p.Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File $control\Verify-DesktopPolicy.ps1 -Role $role -GameRoot $root\$role"
    if($p.FileName.Length+$p.Arguments.Length+4 -gt 1024){throw 'Credentialed verifier command line too long'}
    $p.UserName="Hero$role";$p.Domain=$env:COMPUTERNAME;$p.Password=$credential.Password;$p.LoadUserProfile=$true
    $p.UseShellExecute=$false;$p.CreateNoWindow=$true;$p.WorkingDirectory=$control
    $p.RedirectStandardError=$true;$p.RedirectStandardOutput=$true
    $child=[Diagnostics.Process]::Start($p)
    try{
        $err=$child.StandardError.ReadToEndAsync()
        $out=$child.StandardOutput.ReadToEndAsync()
        if(!$child.WaitForExit(120000)){if(!$child.HasExited){$child.Kill();$child.WaitForExit()};throw "Timed out reading $role effective policy"}
        $details=$err.Result.Trim()
        if($details.Length -gt 2048){$details=$details.Substring(0,2048)}
        if($child.ExitCode -ne 0 -or $out.Result.Trim() -cne 'HERO_DESKTOP_POLICY_OK' -or $details){
            throw "Policy readback failed for $role (exit $($child.ExitCode)): $details"
        }
    }finally{$child.Dispose()}
}
function Initialize-RoleProfile($role,$user,$credential){
    $roleSid=$user.SID.Value
    $expected="C:\Users\Hero$role"
    $readers=@($lab.Host,$lab.Join)
    Protect $root -readers $readers
    Protect $control -readers $readers
    $probe="$control\Initialize-DesktopProfile.ps1"
    $src="$PSScriptRoot\Initialize-DesktopProfile.ps1"
    if(Test-Path -LiteralPath $probe){Assert-Protected $probe}else{[IO.File]::Copy($src,$probe,$false)}
    Pin $probe (Get-FileHash -LiteralPath $src).Hash
    Protect $probe -readers $readers
    $shell=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File $probe -Role $role -ExpectedSid $roleSid"
    if($shell.Length+$arguments.Length+4 -gt 1024){throw 'Profile probe exceeds the credentialed Windows command-line limit'}
    $proc=$null
    try{
        Enable-LocalUser -SID $user.SID
        $proc=Start-Process -FilePath $shell -ArgumentList $arguments -Credential $credential -LoadUserProfile -WorkingDirectory ([Environment]::SystemDirectory) -WindowStyle Hidden -PassThru
        $null=$proc.Handle
        if(!$proc.WaitForExit(120000)){
            if(!$proc.HasExited){$proc.Kill();$proc.WaitForExit()}
            throw "Timed out initializing the Hero$role profile"
        }
        if($proc.ExitCode -ne 0){throw "Hero$role standard profile/identity probe exited $($proc.ExitCode)"}
    }finally{
        if($proc){$proc.Dispose()}
        Disable-LocalUser -SID $user.SID
    }
    $profileInfo=Get-CimInstance Win32_UserProfile -Filter "SID='$roleSid'"
    if(!$profileInfo -or $profileInfo.Special -or $profileInfo.LocalPath -ine $expected -or !(Test-Path -LiteralPath $expected -PathType Container)){throw "Missing or unexpected initialized Hero$role profile"}
    NormalPath $expected
}
if($Action -eq 'Plan'){
    return [pscustomobject]@{Root=$root;StandardAccounts='HeroHost','HeroJoin';Profiles='C:\Users\HeroHost','C:\Users\HeroJoin';
        GameRules='Four outbound program blocks. Wulin.exe and UnityCrashHandler64.exe under each role.';RemoteAddresses=$ranges;
        SourceManifest=$sourceList;Candidate=$candidate;Operations='Create new accounts and profiles; copy pinned files; protect ACLs; add four rules; verify live policy under both standard tokens.'}
}
if($Action -eq 'CheckInputs'){
    Verify-Inputs
    $files=@(Read-Template)
    return [pscustomobject]@{GameAndLoaderFiles=$files.Count;RuntimeInterop='Generate on first role launch and reuse';Candidate=$CandidateHash;Policy=$policyPin}
}
Assert-Admin
if($Action -eq 'Rollback'){
    NormalPath $record
    if(!(Test-Path -LiteralPath $record)){throw 'Missing ownership record; no rollback attempted'}
    foreach($p in $root,$control,$record){Assert-Protected $p}
    $lab=Get-Content -LiteralPath $record -Raw|ConvertFrom-Json
    if($lab.Schema -cne 'hero-desktop-097' -or $lab.Id -cnotmatch '^[a-f0-9]{32}$'){throw 'Invalid ownership record'}
    $processes=@(Get-CimInstance Win32_Process -Filter "Name='Wulin.exe' OR Name='UnityCrashHandler64.exe'")
    if(@($processes|Where-Object { !$_.ExecutablePath -or $_.ExecutablePath -like 'C:\HeroDual\*' }).Count){throw 'Close the test processes before rollback'}
    $owned=@{}
    foreach($role in $roles) {
        $u=Owned-User $role
        if($u){$owned[$role]=$u}
        $sid=if($u){$u.SID.Value}else{$lab.$role}
        if(!$sid){continue}
        $p=Get-CimInstance Win32_UserProfile -Filter "SID='$sid'"
        if($p -and ($p.LocalPath -ine "C:\Users\Hero$role" -or $p.Loaded -or $p.Special)){throw "Unexpected or busy Hero$role profile"}
    }
    # Enumerate one level at a time. Refuse any junction before traversing it.
    $todo=[Collections.Generic.Stack[string]]::new()
    $todo.Push($root)
    while($todo.Count){
        $p=$todo.Pop()
        foreach($item in Get-ChildItem -LiteralPath $p -Force){
            if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Linked lab entry requires inspection: $($item.FullName)"}
            if($item.PSIsContainer){$todo.Push($item.FullName)}
        }
    }
    foreach($role in $roles){if($owned.ContainsKey($role)){Disable-LocalUser -SID $owned[$role].SID}}
    foreach($role in $roles){
        $sid=if($owned.ContainsKey($role)){$owned[$role].SID.Value}else{$lab.$role}
        if(!$sid){continue}
        $p=Get-CimInstance Win32_UserProfile -Filter "SID='$sid'"
        if($p){Remove-CimInstance -InputObject $p}
        if($owned.ContainsKey($role)){Remove-LocalUser -SID $owned[$role].SID}
    }
    foreach($role in $roles){foreach($bin in 'Wulin','UnityCrashHandler64'){
        $name=Get-RuleName $role $bin
        $rule=Get-NetFirewallRule -PolicyStore PersistentStore -Name $name -ErrorAction SilentlyContinue
        if($rule){
            if($rule.Group -cne "HeroDual/$($lab.Id)" -or ($rule|Get-NetFirewallApplicationFilter).Program -ine "$root\$role\$bin.exe"){throw "Unowned rule $name"}
            Remove-NetFirewallRule -PolicyStore PersistentStore -Name $name
        }
    }}
    if((Resolve-Path -LiteralPath $root).Path -ine 'C:\HeroDual'){throw 'Unexpected rollback root'}
    Remove-Item -LiteralPath 'C:\HeroDual' -Recurse -Force
    return
}
Verify-Inputs
$resuming=$Action -eq 'Resume'
$repin=$Action -eq 'Repin'
$finishing=$Action -in 'Finish','Repin'
$files=@(Read-Template)
$copyComplete=@{Host=$false;Join=$false}
$existingRules=@{}
if($finishing){
    if(!$ResumeDeploymentId -or !$ResumeHostSid -or !$ResumeJoinSid -or $ResumeHostSid -eq $ResumeJoinSid){throw 'Finish requires the observed deployment ID and both original SIDs'}
    foreach($p in $root,$control,$record,"$control\provision-error.json"){Assert-Protected $p}
    $prior=Get-Content -LiteralPath $record -Raw|ConvertFrom-Json
    $failureState=Get-Content -LiteralPath "$control\provision-error.json" -Raw|ConvertFrom-Json
    $priorPins=@($CandidateHash)
    if($repin){
        if($CandidateHash -ine $revisedCandidate -or $ResumeDeploymentId -cne '15783772a23045739a7bccfda0f95846' -or
            $ResumeHostSid -cne 'S-1-5-21-921244170-241088036-1147749205-1005' -or
            $ResumeJoinSid -cne 'S-1-5-21-921244170-241088036-1147749205-1006' -or
            ($failureState.Action -cne 'Repin' -and ($failureState.Action -cne 'Finish' -or $failureState.Stage -cne 'Host standard-token policy verification'))){
            throw 'Unexpected source deployment or target for policy migration'
        }
        $priorPins+=@($previousCandidate)
    }
    if($prior.Schema -cne 'hero-desktop-097' -or $prior.Id -cne $ResumeDeploymentId -or $prior.Host -cne $ResumeHostSid -or $prior.Join -cne $ResumeJoinSid -or
        $prior.Ready -isnot [bool] -or $prior.Ready -or $prior.Plugin -notin $priorPins -or $prior.CrashHash -cne '98414D5B0380DFB469CDBE5B77E70A92C0703E53F00851D0CCD943EA3BA190A4' -or
        $failureState.Id -cne $prior.Id -or $failureState.Status -cne 'Incomplete' -or
        (!$repin -and $failureState.Action -cne 'Finish' -and ($failureState.Action -cne 'Resume' -or $failureState.Stage -cne 'Host outbound firewall rule for Wulin'))){
        throw 'Finish requires the original post-Host staging failure or a failed Finish attempt'
    }
    $known=@('deployment.json','provision-error.json','Initialize-DesktopProfile.ps1','Observe-Role.ps1','Start-DesktopRole.ps1','Verify-DesktopPolicy.ps1')
    if($repin){
        $backup="$control\previous-837036a2"
        $archived="$mod\build\replay-desktop-0.9.7-837036a2"
        Pin "$archived\$dll" $previousCandidate
        Pin "$archived\Verify-DesktopPolicy.ps1" $previousPolicy
        $known+='previous-837036a2'
        $backupPins=@{$dll=$previousCandidate;'Verify-DesktopPolicy.ps1'=$previousPolicy;'Host.pending'=$revisedCandidate;'Join.pending'=$revisedCandidate;'verifier.pending'=$policyPin}
        if(Test-Path -LiteralPath $backup){
            Assert-Protected $backup
            foreach($entry in Get-ChildItem -LiteralPath $backup -Force){
                if($entry.PSIsContainer -or !$backupPins.ContainsKey($entry.Name)){throw 'Unexpected policy backup entry'}
                Assert-Protected $entry.FullName
                Pin $entry.FullName $backupPins[$entry.Name]
            }
        }
    }
    if(@(Get-ChildItem -LiteralPath $control -Force|Where-Object Name -cnotin $known).Count -or
        @(Get-ChildItem -LiteralPath $root -Force|Where-Object Name -cnotin 'Control','Host','Join').Count){throw 'Unexpected staged layout'}
    foreach($name in $known|Where-Object { $_ -like '*.ps1' }){
        Assert-Protected "$control\$name"
        if($repin -and $name -eq 'Verify-DesktopPolicy.ps1'){
            if((Get-FileHash -LiteralPath "$control\$name").Hash -cnotin $previousPolicy,$policyPin){throw 'Unexpected installed verifier'}
            continue
        }
        $source=if($name -ceq 'Observe-Role.ps1'){"$PSScriptRoot\..\desktop-smoke\$name"}else{"$PSScriptRoot\$name"}
        Pin "$control\$name" (Get-FileHash $source).Hash
    }
    foreach($role in $roles){
        $sid=$prior.$role
        $u=Get-LocalUser -Name "Hero$role"
        if($u.Enabled -or $u.SID.Value -cne $sid -or $u.Description -cne "HeroDual/$ResumeDeploymentId/$role" -or
            $sid -notin @(Get-LocalGroupMember -SID (Sid 'S-1-5-32-545')|ForEach-Object {$_.SID.Value}) -or
            $sid -in @(Get-LocalGroupMember -SID (Sid $admin)|ForEach-Object {$_.SID.Value})){throw "Unexpected Hero$role account"}
        $userProfile=Get-CimInstance Win32_UserProfile -Filter "SID='$sid'"
        if(!$userProfile -or $userProfile.Special -or $userProfile.Loaded -or $userProfile.LocalPath -ine "C:\Users\Hero$role"){throw "Unexpected or busy Hero$role profile"}
        NormalPath $userProfile.LocalPath
        foreach($path in "$($userProfile.LocalPath)\AppData\LocalLow\DefaultCompany\Wulin","$($userProfile.LocalPath)\AppData\Local\HeroCoop097"){
            NormalPath $path
            if(Test-Path -LiteralPath $path){throw "Hero$role already has game data"}
        }
        $copyComplete[$role]=Test-Path -LiteralPath "$root\$role" -PathType Container
        if($copyComplete[$role]){
            if($role -eq 'Join' -and !$repin -and $failureState.Action -ne 'Finish'){throw 'Unexpected preexisting Join copy'}
            $deployedDll="$root\$role\BepInEx\plugins\$dll"
            NormalPath $deployedDll
            $installed=(Get-FileHash -LiteralPath $deployedDll).Hash
            if($installed -cnotin $priorPins){throw "Invalid $role candidate"}
            Confirm-GameCopy $role $sid $files $installed
        }elseif($role -eq 'Host' -or $repin){throw 'Incomplete role staging'}
    }
    $hostCfg=[IO.File]::ReadAllLines("$root\Host\BepInEx\config\local.herosadventure.coop.diagnostics.cfg")
    $tokenRow=@($hostCfg|Where-Object {$_ -cmatch '^SessionToken = [A-F0-9]{32}$'})
    $campaignRow=@($hostCfg|Where-Object {$_ -cmatch '^CampaignId = [a-f0-9-]{36}$'})
    if($tokenRow.Count -ne 1 -or $campaignRow.Count -ne 1){throw 'Invalid Host pairing config'}
    $token=$tokenRow[0].Substring(15)
    $campaign=$campaignRow[0].Substring(13)
    $guid=[guid]::Empty
    if(![guid]::TryParseExact($campaign,'D',[ref]$guid) -or $guid -eq [guid]::Empty){throw 'Invalid Host campaign'}
    foreach($role in $roles){
        if($copyComplete[$role]){
            $actual=[IO.File]::ReadAllLines("$root\$role\BepInEx\config\local.herosadventure.coop.diagnostics.cfg")
            if(($actual -join "`n") -cne ((Config-Lines $role $token $campaign) -join "`n")){throw "Unexpected $role configuration"}
        }
    }
    $programs=@{}
    foreach($role in $roles){foreach($bin in 'Wulin','UnityCrashHandler64'){$programs["HeroDual-$ResumeDeploymentId-$role-$bin-Outbound"]="$root\$role\$bin.exe"}}
    foreach($rule in (Get-NetFirewallRule -PolicyStore PersistentStore -All|Where-Object {$_.Name -like "HeroDual-$ResumeDeploymentId-*" -or $_.Group -eq "HeroDual/$ResumeDeploymentId"})){
        if((!$repin -and $failureState.Action -cne 'Finish') -or !$programs.ContainsKey($rule.Name) -or $rule.Group -cne "HeroDual/$ResumeDeploymentId" -or
            $rule.Direction -ne 'Outbound' -or $rule.Action -ne 'Block' -or $rule.Profile -ne 'Any' -or $rule.Enabled -ne 'True'){throw 'Unexpected preexisting deployment rule'}
        $network=$rule|Get-NetFirewallAddressFilter
        $ports=$rule|Get-NetFirewallPortFilter
        $addresses=@($network.RemoteAddress|ForEach-Object {if($_ -eq '::/0'){$ranges[2]}else{$_}}|Sort-Object)
        if(($rule|Get-NetFirewallApplicationFilter).Program -ine $programs[$rule.Name] -or
            $network.LocalAddress -ne 'Any' -or ($addresses -join '|') -cne (($ranges|Sort-Object) -join '|') -or
            $ports.Protocol -notin 'Any','256' -or $ports.LocalPort -ne 'Any' -or $ports.RemotePort -ne 'Any'){
            throw 'Changed preexisting deployment rule filters'
        }
        $existingRules[$rule.Name]=$rule
    }
    if($repin){
        if($existingRules.Count -ne 4){throw 'Policy migration requires all four existing rules'}
        $shell=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
        foreach($role in $roles){
            $observed=@(& $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PSScriptRoot\Verify-DesktopPolicy.ps1" -NetworkPolicyOnly -Role $role -GameRoot "$root\$role" -DeploymentId $prior.Id)
            if($LASTEXITCODE -ne 0 -or $observed.Count -ne 1 -or $observed[0] -cne 'HERO_DESKTOP_NETWORK_FILTERS_OK'){throw "Effective $role filters failed migration preflight"}
        }
    }
}elseif($resuming){
    if(!$ResumeDeploymentId -or !$ResumeHostSid){throw 'Resume requires the independently observed deployment ID and Host SID'}
    foreach($p in $root,$control,$record){Assert-Protected $p}
    $prior=Get-Content -LiteralPath $record -Raw|ConvertFrom-Json
    if($prior.Schema -cne 'hero-desktop-097' -or $prior.Id -cne $ResumeDeploymentId -or $prior.Host -cne $ResumeHostSid -or
        $prior.Join -or $prior.Ready -isnot [bool] -or $prior.Ready -or $prior.Plugin -ine $CandidateHash -or
        $prior.CrashHash -cne '98414D5B0380DFB469CDBE5B77E70A92C0703E53F00851D0CCD943EA3BA190A4'){
        throw 'Unexpected partial deployment identity or stage'
    }
    if(@(Get-ChildItem -LiteralPath $root -Force | Where-Object Name -cne 'Control').Count -or
        @(Get-ChildItem -LiteralPath $control -Force | Where-Object Name -cnotin 'deployment.json','provision-error.json','Initialize-DesktopProfile.ps1').Count){throw 'Resume requires an empty role staging area'}
    if(Test-Path -LiteralPath "$control\Initialize-DesktopProfile.ps1"){
        Assert-Protected "$control\Initialize-DesktopProfile.ps1"
        Pin "$control\Initialize-DesktopProfile.ps1" (Get-FileHash "$PSScriptRoot\Initialize-DesktopProfile.ps1").Hash
    }
    if(Test-Path -LiteralPath "$control\provision-error.json"){Assert-Protected "$control\provision-error.json"}
    $existing=Get-LocalUser -Name HeroHost
    if($existing.Enabled -or $existing.SID.Value -cne $ResumeHostSid -or $existing.Description -cne "HeroDual/$ResumeDeploymentId/Host" -or
        $ResumeHostSid -in @(Get-LocalGroupMember -SID (Sid $admin)|ForEach-Object {$_.SID.Value}) -or
        $ResumeHostSid -notin @(Get-LocalGroupMember -SID (Sid 'S-1-5-32-545')|ForEach-Object {$_.SID.Value})){
        throw 'Resume requires the originally disabled standard Host account'
    }
    if(@(Get-NetFirewallRule -PolicyStore PersistentStore -All | Where-Object {$_.Name -like "HeroDual-$ResumeDeploymentId-*" -or $_.Group -eq "HeroDual/$ResumeDeploymentId"}).Count){
        throw 'Resume refuses a deployment that already has firewall rules'
    }
    if(Get-CimInstance Win32_UserProfile -Filter "SID='$ResumeHostSid'"){throw 'Host profile has already been initialized'}
}elseif(Test-Path -LiteralPath $root){throw 'C:\HeroDual exists. Existing directories are never adopted.'}
foreach($role in $roles){
    if($finishing){continue}
    if(((!$resuming -or $role -ne 'Host') -and (Get-LocalUser -Name "Hero$role" -ErrorAction SilentlyContinue)) -or (Test-Path -LiteralPath "C:\Users\Hero$role") -or
        (Get-CimInstance Win32_UserProfile -Filter "LocalPath='C:\\Users\\Hero$role'")){throw "Existing Hero$role identity/profile"}
}
$identity=if($resuming -or $finishing){$prior.Id}else{[guid]::NewGuid().ToString('N')}
if(!$finishing){
$campaign=[guid]::NewGuid().ToString('D')
$bytes=New-Object byte[] 16
$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
try {$rng.GetBytes($bytes)} finally {$rng.Dispose()}
$token=[BitConverter]::ToString($bytes).Replace('-','')
}
$lab=[ordered]@{Schema='hero-desktop-097';Id=$identity;Host='';Join='';Ready=$false;Plugin=$CandidateHash.ToUpperInvariant();
    CrashHash='98414D5B0380DFB469CDBE5B77E70A92C0703E53F00851D0CCD943EA3BA190A4'}
if($resuming){$lab.Host=$ResumeHostSid}
if($finishing){$lab.Host=$ResumeHostSid;$lab.Join=$ResumeJoinSid}
if($repin){$lab.Plugin=$prior.Plugin}
$credentials=@{}
foreach($role in $roles){
    $given=if($role -eq 'Host'){$HostCredential}else{$JoinCredential}
    if($given){
        if($given.UserName -ine "$env:COMPUTERNAME\Hero$role"){throw "Only the local Hero$role credential may be supplied"}
        $password=$given.Password.Copy()
    }elseif($finishing){$password=Read-Host "Existing password for disposable Hero$role" -AsSecureString}
    else{$password=Read-Host "Set a new, unique password for standard account Hero$role" -AsSecureString}
    if(!$password.Length){throw 'Empty account password'}
    $credentials[$role]=[pscredential]::new("$env:COMPUTERNAME\Hero$role",$password)
}
$step='Initialize deployment record'
$managedRoot=$resuming -or $finishing
try {
    if($repin){
        $step='Upgrade disabled deployment policy pin'
        if(!(Test-Path -LiteralPath $backup)){[void](New-Item -ItemType Directory -Path $backup);Protect $backup}
        foreach($name in $dll,'Verify-DesktopPolicy.ps1'){
            if(!(Test-Path -LiteralPath "$backup\$name")){[IO.File]::Copy("$archived\$name","$backup\$name",$false)}
            Pin "$backup\$name" $backupPins[$name]
        }
        foreach($role in $roles){
            Replace-PinnedFile $candidate "$root\$role\BepInEx\plugins\$dll" "$backup\$role.pending" $previousCandidate $revisedCandidate
        }
        Replace-PinnedFile "$PSScriptRoot\Verify-DesktopPolicy.ps1" "$control\Verify-DesktopPolicy.ps1" "$backup\verifier.pending" $previousPolicy $policyPin
        $lab.Plugin=$revisedCandidate
        Save-Record
    }
    if(!$resuming -and !$finishing){
        [void](New-Item -ItemType Directory -Path $root)
        Protect $root
        [void](New-Item -ItemType Directory -Path $control)
        Protect $control
        Save-Record
        $managedRoot=$true
    }
    foreach($role in $roles){
        if($finishing){continue}
        $step="$role account and membership"
        if($resuming -and $role -eq 'Host'){
            $u=Owned-User $role
            if(!$u -or $u.Enabled -or $u.SID.Value -cne $ResumeHostSid){throw 'Host changed during resume'}
            Set-LocalUser -SID $u.SID -Password $credentials[$role].Password
        }else{$u=New-LocalUser -Name "Hero$role" -Password $credentials[$role].Password -Disabled -Description "HeroDual/$identity/$role"}
        $lab[$role]=$u.SID.Value
        Save-Record
        $usersGroup=Sid 'S-1-5-32-545'
        if($u.SID.Value -notin @(Get-LocalGroupMember -SID $usersGroup|ForEach-Object {$_.SID.Value})){Add-LocalGroupMember -SID $usersGroup -Member $u}
        if($u.SID.Value -in @(Get-LocalGroupMember -SID (Sid $admin)|ForEach-Object {$_.SID.Value})){throw "Unexpected administrator Hero$role"}
        $step="$role standard-token profile initialization"
        Initialize-RoleProfile $role $u $credentials[$role]
    }
    if(!$finishing){
    $step='Install protected role launchers'
    $readers=@($lab.Host,$lab.Join)
    Protect $root -readers $readers
    Protect $control -readers $readers
    foreach($name in 'Verify-DesktopPolicy.ps1','Start-DesktopRole.ps1'){
        Copy-Item -LiteralPath "$PSScriptRoot\$name" -Destination "$control\$name"
        Protect "$control\$name" -readers $readers
    }
    $observer="$PSScriptRoot\..\desktop-smoke\Observe-Role.ps1"
    [IO.File]::Copy($observer,"$control\Observe-Role.ps1",$false)
    Pin "$control\Observe-Role.ps1" (Get-FileHash $observer).Hash
    Protect "$control\Observe-Role.ps1" -readers $readers
    }
    foreach($role in $roles){
        $step="$role game and loader staging"
        $sid=$lab[$role]
        $game="$root\$role"
        if(!$copyComplete[$role]){
        [void](New-Item -ItemType Directory -Path $game)
        Protect $game -readers @($sid)
        foreach($f in $files){
            $dst="$game\$($f.File)"
            [void][IO.Directory]::CreateDirectory((Split-Path $dst))
            [IO.File]::Copy("$template\$($f.File)",$dst,$false)
            Pin $dst $f.SHA256
        }
        $be="$game\BepInEx"
        [void][IO.Directory]::CreateDirectory("$be\plugins")
        [void][IO.Directory]::CreateDirectory("$be\patchers")
        Protect "$be\patchers" -readers @($sid)
        $bepConfig="$be\config\BepInEx.cfg"
        [IO.File]::WriteAllBytes($bepConfig,(Get-ConfigBytes $bepConfig))
        Copy-Item -LiteralPath $candidate -Destination "$be\plugins\$dll"
        Pin "$be\plugins\$dll" $CandidateHash
        foreach($path in "$game\Wulin.exe","$game\UnityCrashHandler64.exe",$be,"$be\plugins","$be\plugins\$dll"){Protect $path -readers @($sid)}
        foreach($name in 'cache','interop','dummy','coop-diagnostics','coop-stash-deposit-v1','coop-withdrawal-v1'){
            [void][IO.Directory]::CreateDirectory("$be\$name")
            Protect "$be\$name" -writer $sid
        }
        [void](New-Item -ItemType File "$be\LogOutput.log")
        Protect "$be\LogOutput.log" -writer $sid
        $cfg=Config-Lines $role $token $campaign
        $cfg|Set-Content -LiteralPath "$be\config\local.herosadventure.coop.diagnostics.cfg" -Encoding ASCII
        # BepInEx may persist config defaults on startup. Only config files are writable.
        foreach($cfgFile in Get-ChildItem -LiteralPath "$be\config" -File){Protect $cfgFile.FullName -writer $sid}
        }
        foreach($bin in 'Wulin','UnityCrashHandler64'){
            $step="$role outbound firewall rule for $bin"
            $name=Get-RuleName $role $bin
            if($existingRules.ContainsKey($name)){
                if(($existingRules[$name]|Get-NetFirewallApplicationFilter).Program -ine "$game\$bin.exe"){throw 'Preexisting rule targets the wrong program'}
                continue
            }
            [void](New-NetFirewallRule -PolicyStore PersistentStore -Name $name -DisplayName $name -Group "HeroDual/$identity" -Direction Outbound -Action Block -Profile Any -Protocol Any -Program "$game\$bin.exe" -RemoteAddress $ranges -Enabled True)
        }
    }
    $lab.Ready=$true
    Save-Record
    foreach($role in $roles){
        $step="$role standard-token policy verification"
        Enable-LocalUser -SID (Sid $lab[$role])
        Invoke-PolicyProbe $role $credentials[$role]
    }
    'Both standard role tokens passed desktop policy verification. No game was launched.'
} catch {
    $failure=$_
    if(!$managedRoot){throw}
    $message=$failure.Exception.Message
    if($token){$message=$message.Replace($token,'[redacted token]')}
    $message=$message -replace '(?i)(SessionToken|Password)\s*=\s*[^;\r\n ]+','$1=[redacted]'
    $issues=@()
    foreach($role in $roles){
        try{$u=Owned-User $role;if($u){Disable-LocalUser -SID $u.SID}}
        catch{$issues+="Could not disable or confirm Hero$role ($($_.Exception.GetType().Name))"}
    }
    $lab.Ready=$false
    try{Save-Record}catch{$issues+='Could not persist Ready=false'}
    $report=[ordered]@{TimeUtc=[datetime]::UtcNow.ToString('o');Id=$lab.Id;Action=$Action;Stage=$step;Status='Incomplete';Type=$failure.Exception.GetType().FullName;
        ErrorId=$failure.FullyQualifiedErrorId;Line=$failure.InvocationInfo.ScriptLineNumber;Message=$message;CleanupIssues=@($issues)}
    try{
        Assert-Protected $control
        $errorPath="$control\provision-error.json"
        if(Test-Path -LiteralPath $errorPath){Assert-Protected $errorPath}
        [IO.File]::WriteAllText($errorPath,($report|ConvertTo-Json))
        Protect $errorPath -readers @([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)
    }catch{[Console]::Error.WriteLine('Provisioning failure record could not be written')}
    [Console]::Error.WriteLine(($report|ConvertTo-Json -Compress))
    throw "Desktop provisioning stopped at '$step' (line $($report.Line)): $message"
} finally {
    foreach($role in $roles){$credentials[$role].Password.Dispose()}
}
