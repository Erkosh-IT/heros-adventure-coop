[CmdletBinding()]
param([ValidateSet('Plan','Apply')][string]$Action='Plan')
$ErrorActionPreference='Stop'
$env:PSModulePath=[IO.Path]::Combine([Environment]::SystemDirectory,'WindowsPowerShell','v1.0','Modules')
. "$PSScriptRoot\DesktopLoader.Common.ps1"
$root='C:\HeroDual'
$control="$root\Control"
$backup="$control\loader-before-6d9b801b"
$projectId='15783772a23045739a7bccfda0f95846'
$candidate='6D9B801BC078B32008B6F23D680AF59C7B89E8576D9E59AA29511026DA7C6611'
$sids=@{Host='S-1-5-21-921244170-241088036-1147749205-1005';Join='S-1-5-21-921244170-241088036-1147749205-1006'}
$admins='S-1-5-32-544';$system='S-1-5-18'
$roles='Host','Join'
$list=(Resolve-Path "$PSScriptRoot\..\..\build\thelastgame-dual-23c736ab09\control\files.json").Path
if((Get-FileHash -LiteralPath $list).Hash -cne '3B7C968FA34A95FB4B55162A22C15111BD311BEC372A0F04D4140B354FC2A9A3'){throw 'Unexpected template manifest'}
$files=(Get-Content $list -Raw|ConvertFrom-Json)
$libs=@($files|Where-Object {$_.File.StartsWith('BepInEx\unity-libs\',[StringComparison]::Ordinal)})
if($libs.Count -ne 66 -or @($libs|Where-Object File -like '*.dll').Count -ne 65){throw 'Unexpected pinned library inventory'}
if($Action -eq 'Plan'){
    return [pscustomobject]@{Roles=$roles;Deployment=$projectId;PluginSHA256=$candidate;
        Validate='Existing SIDs, active deployment, stopped game, both role locks, 65 library DLLs and one zip per copy';
        Backup=$backup;Changes=@('Save original per-role loader configs in protected Control','Clear the [IL2CPP] UnityBaseLibrariesSource config value',
        'Create or verify an empty BepInEx\patchers directory readable by that role');Launches=0}
}
$principal=[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if(![Environment]::Is64BitProcess -or $PSVersionTable.PSEdition -ne 'Desktop' -or !$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Apply requires elevated x64 Windows PowerShell'}
function Ordinary($path){
    $p=[IO.Path]::GetFullPath($path)
    while($p){
        if((Test-Path -LiteralPath $p) -and ((Get-Item -Force -LiteralPath $p).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Linked path $p"}
        $p=Split-Path -Parent $p
    }
}
function Protected($path,[string]$roleWriter=''){
    Ordinary $path
    $acl=Get-Acl -LiteralPath $path
    if($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $admins,$system){throw "Unexpected owner $path"}
    $write=[Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
    foreach($a in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($a.AccessControlType -eq 'Allow' -and $a.IdentityReference.Value -notin $admins,$system,$roleWriter -and ($a.FileSystemRights -band $write)){throw "Unexpected write rights $path"}
    }
}
function Set-FolderAccess($path,[string]$reader=''){
    $acl=[Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true,$false)
    $acl.SetOwner([Security.Principal.SecurityIdentifier]::new($admins))
    foreach($s in @($admins,$system,$reader)|Where-Object {$_}){
        $rights=if($s -eq $reader){'ReadAndExecute'}else{'FullControl'}
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]::new($s),$rights,'ContainerInherit,ObjectInherit','None','Allow'))
    }
    Set-Acl -LiteralPath $path -AclObject $acl
}
function Pin($path,$expected){if((Get-FileHash -LiteralPath $path).Hash -cne $expected){throw "Hash mismatch at $path"}}
function Check-Patchers($directory,$sid){
    Protected $directory
    if(@(Get-ChildItem -Force -LiteralPath $directory).Count){throw "Nonempty patchers directory $directory"}
    $rights=[Security.AccessControl.FileSystemRights]::ReadAndExecute
    $access=(Get-Acl $directory).GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])
    if(!@($access|Where-Object {$_.IdentityReference.Value -eq $sid -and $_.AccessControlType -eq 'Allow' -and ($_.FileSystemRights -band $rights) -eq $rights}).Count){throw "Role lacks read/execute on $directory"}
}
$record="$control\deployment.json"
foreach($p in $root,$control,$record){Protected $p}
$lab=Get-Content -LiteralPath $record -Raw|ConvertFrom-Json
if($lab.Schema -cne 'hero-desktop-097' -or $lab.Id -cne $projectId -or $lab.Plugin -cne $candidate -or $lab.Ready -ne $true){throw 'Unexpected active deployment'}
$running=Get-CimInstance Win32_Process -Filter "Name='Wulin.exe' OR Name='UnityCrashHandler64.exe'"
if(@($running|Where-Object {$null -ne $_ -and (!$_.ExecutablePath -or $_.ExecutablePath -like 'C:\HeroDual\*')}).Count){throw 'Close the owned test processes first'}
$checks=@{};$locks=@()
try{
    foreach($role in $roles){
        $sid=$sids[$role]
        $u=Get-LocalUser -Name "Hero$role"
        if($u.SID.Value -cne $sid -or $lab.$role -cne $sid -or $u.Description -cne "HeroDual/$projectId/$role"){throw "Unexpected $role identity"}
        $roleLock="C:\Users\Hero$role\AppData\Local\HeroCoop097\active.lock"
        Ordinary $roleLock
        $locks+=[IO.File]::Open($roleLock,'Open','Read','None')
        $game="$root\$role";$be="$game\BepInEx";$cfg="$be\config\BepInEx.cfg"
        foreach($p in $game,"$game\Wulin.exe",$be,"$be\core","$be\plugins","$be\plugins\HerosAdventureCoop.Diagnostics.dll","$be\config","$be\unity-libs"){Protected $p}
        Pin "$game\Wulin.exe" 'BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174'
        Pin "$be\plugins\HerosAdventureCoop.Diagnostics.dll" $candidate
        $items=@(Get-ChildItem -Force -LiteralPath "$be\unity-libs")
        if($items.Count -ne $libs.Count -or @($items|Where-Object {$_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)}).Count){throw "Unexpected $role unity-libs tree"}
        foreach($lib in $libs){$path="$game\$($lib.File)";Protected $path;Pin $path $lib.SHA256}
        Ordinary "$be\patchers"
        if(Test-Path -LiteralPath "$be\patchers"){Check-Patchers "$be\patchers" $sid}
        Protected $cfg $sid
        $state=Get-Item -LiteralPath $cfg
        if($state.Length -lt 1 -or $state.Length -gt 1048576){throw 'Unexpected config size'}
        $after=Get-ConfigBytes $cfg
        $checks[$role]=@{Config=$cfg;Original=(Get-FileHash $cfg).Hash;After=(Get-BytesHash $after);Bytes=$after;Patches="$be\patchers"}
    }
    Ordinary $backup
    if(Test-Path -LiteralPath $backup){
        Protected $backup
        foreach($entry in Get-ChildItem -Force -LiteralPath $backup){
            if($entry.PSIsContainer -or $entry.Name -cnotin 'Host.cfg','Join.cfg','Host.pending','Join.pending'){throw "Unknown backup entry $($entry.Name)"}
            Protected $entry.FullName
        }
    }
    foreach($role in $roles){
        $c=$checks[$role]
        if(Test-Path -LiteralPath "$backup\$role.cfg"){
            $prior=(Get-FileHash "$backup\$role.cfg").Hash
            $derived=Get-BytesHash (Get-ConfigBytes "$backup\$role.cfg")
            if($c.Original -cnotin $prior,$derived -or $derived -cne $c.After){throw "Config changed outside the $role repair"}
        }
        if(Test-Path -LiteralPath "$backup\$role.pending"){Pin "$backup\$role.pending" $c.After}
    }
    if(!(Test-Path -LiteralPath $backup)){[void][IO.Directory]::CreateDirectory($backup);Set-FolderAccess $backup}
    foreach($role in $roles){
        $c=$checks[$role];$back="$backup\$role.cfg"
        if(!(Test-Path -LiteralPath $back)){[IO.File]::Copy($c.Config,$back,$false);Pin $back $c.Original}
    }
    foreach($role in $roles){
        $c=$checks[$role]
        if($c.Original -cne $c.After){
            $temp="$backup\$role.pending"
            if(!(Test-Path -LiteralPath $temp)){[IO.File]::WriteAllBytes($temp,$c.Bytes)}
            Pin $temp $c.After
            Pin $c.Config $c.Original
            [IO.File]::Replace($temp,$c.Config,[Management.Automation.Language.NullString]::Value)
        }
        Pin $c.Config $c.After
        Protected $c.Config $sids[$role]
        if(!(Test-Path -LiteralPath $c.Patches)){[void][IO.Directory]::CreateDirectory($c.Patches);Set-FolderAccess $c.Patches $sids[$role]}
        Check-Patchers $c.Patches $sids[$role]
        [pscustomobject]@{Role=$role;UnityLibraries=65;ArchiveVerified=$true;ConfigBefore=$c.Original;ConfigAfter=$c.After;Patchers='Empty/role RX';Backup="$backup\$role.cfg"}
    }
}finally{foreach($handle in $locks){$handle.Dispose()}}
