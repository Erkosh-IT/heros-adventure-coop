[CmdletBinding(DefaultParameterSetName='Role')]
param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
      [Parameter(Mandatory)][string]$GameRoot,
      [Parameter(Mandatory,ParameterSetName='Filters')][switch]$NetworkPolicyOnly,
      [Parameter(Mandatory,ParameterSetName='Filters')][ValidatePattern('^[a-f0-9]{32}$')][string]$DeploymentId)
$ErrorActionPreference='Stop'
$env:PSModulePath=[IO.Path]::Combine([Environment]::SystemDirectory,'WindowsPowerShell','v1.0','Modules')
$ProgressPreference='SilentlyContinue'
function Require($condition,[string]$message) { if (!$condition) { throw $message } }
function FilterText($values) {
    (@($values | ForEach-Object {
        $s=([string]$_).Trim()
        if ($s -eq '::-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff') {'::/0'} else {$s}
    } | Sort-Object) -join '|')
}
function ProtectedPath([string]$path) {
    $item=Get-Item -LiteralPath $path -Force
    Require (!($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) "Linked path $path"
    $acl=Get-Acl -LiteralPath $path
    $trusted=@('S-1-5-32-544','S-1-5-18')
    Require ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -in $trusted) "Unexpected owner at $path"
    foreach ($ace in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if ($ace.AccessControlType -eq 'Allow' -and $ace.IdentityReference.Value -notin $trusted) {
            $writes=[Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
            Require (!(($ace.FileSystemRights -band $writes) -as [int])) "Non-admin write permitted at $path"
        }
    }
}
function Is-Enforced($statuses) {
    $states=@($statuses)
    return (($states -contains 'Enforced' -or $states -contains 'Full') -and
        !@($states | Where-Object {$_ -notin 'Enforced','Full','ProfileInactive'}).Count)
}
function Confirm-NetworkPolicy($DeploymentId,$Role,$GameRoot) {
    Require ((Get-Service MpsSvc).Status -eq 'Running' -and (Get-Service BFE).Status -eq 'Running') 'Firewall services unavailable'
    $profiles=@(Get-NetFirewallProfile -PolicyStore ActiveStore)
    Require ((FilterText $profiles.Name) -eq 'Domain|Private|Public') 'Incomplete profile readback'
    foreach ($f in $profiles) {
        Require ($f.Enabled -eq 'True' -and $f.AllowLocalFirewallRules -ne 'False' -and
            !@($f.DisabledInterfaceAliases | Where-Object { $_ -and $_ -ne 'NotConfigured' }).Count) "Unenforced profile $($f.Name)"
    }
    foreach ($b in (Get-NetFirewallSecurityFilter -All -PolicyStore ActiveStore | Where-Object OverrideBlockRules -eq $true)) {
        Require (!@(Get-NetFirewallRule -AssociatedNetFirewallSecurityFilter $b | Where-Object { $_.Enabled -eq 'True' -and $_.Action -eq 'Allow' }).Count) 'Authenticated bypass rule'
    }
    $ranges=FilterText @('0.0.0.0-127.0.0.0','127.0.0.2-255.255.255.255','::/0')
    foreach ($exe in 'Wulin','UnityCrashHandler64') { foreach ($direction in 'Outbound') {
        $name="HeroDual-$DeploymentId-$Role-$exe-$direction"
        $rules=@(Get-NetFirewallRule -Name $name -PolicyStore ActiveStore -TracePolicyStore)
        Require ($rules.Count -eq 1) "Missing effective $name"
        $r=$rules[0]
        Require ($r.Enabled -eq 'True' -and $r.Action -eq 'Block' -and $r.Direction -eq $direction -and
            $r.Profile -eq 'Any' -and $r.PolicyStoreSourceType -eq 'Local' -and $r.PrimaryStatus -eq 'OK' -and
            (Is-Enforced $r.EnforcementStatus) -and
            $r.LooseSourceMapping -ne 'True' -and $r.LocalOnlyMapping -ne 'True') "Ineffective rule $name"
        $a=$r|Get-NetFirewallApplicationFilter
        $addr=$r|Get-NetFirewallAddressFilter
        $port=$r|Get-NetFirewallPortFilter
        $security=$r|Get-NetFirewallSecurityFilter
        Require ([Environment]::ExpandEnvironmentVariables($a.Program) -ieq "$GameRoot\$exe.exe" -and
            (FilterText $addr.RemoteAddress) -ceq $ranges -and (FilterText $addr.LocalAddress) -eq 'Any' -and
            $port.Protocol -in 'Any','256' -and $port.LocalPort -eq 'Any' -and $port.RemotePort -eq 'Any' -and
            $a.Package -in $null,'','Any' -and $security.LocalUser -in $null,'','Any' -and
            $security.RemoteUser -in $null,'','Any' -and $security.RemoteMachine -in $null,'','Any' -and
            $security.Authentication -in 'NotRequired','NotConfigured' -and
            ($r|Get-NetFirewallServiceFilter).Service -in $null,'','Any' -and
            ($r|Get-NetFirewallInterfaceFilter).InterfaceAlias -eq 'Any' -and
            ($r|Get-NetFirewallInterfaceTypeFilter).InterfaceType -eq 'Any') "Scoped filter mismatch $name"
    }}
}
try {
    if($NetworkPolicyOnly){
        Require ($GameRoot -ieq "C:\HeroDual\$Role") 'Wrong game root'
        Confirm-NetworkPolicy $DeploymentId $Role $GameRoot
        'HERO_DESKTOP_NETWORK_FILTERS_OK'
        exit 0
    }
    Require ([Environment]::Is64BitProcess -and $PSCommandPath -ieq 'C:\HeroDual\Control\Verify-DesktopPolicy.ps1') 'Unexpected verifier location'
    Require ($GameRoot -ieq "C:\HeroDual\$Role") 'Wrong game root'
    foreach ($p in @('C:\HeroDual','C:\HeroDual\Control',$PSCommandPath,'C:\HeroDual\Control\deployment.json',$GameRoot,
          "$GameRoot\Wulin.exe","$GameRoot\UnityCrashHandler64.exe","$GameRoot\BepInEx","$GameRoot\BepInEx\plugins",
          "$GameRoot\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll")) { ProtectedPath $p }
    $lab=Get-Content 'C:\HeroDual\Control\deployment.json' -Raw | ConvertFrom-Json
    $id=[Security.Principal.WindowsIdentity]::GetCurrent()
    $principal=[Security.Principal.WindowsPrincipal]::new($id)
    Require ($lab.Schema -ceq 'hero-desktop-097' -and $lab.Ready -eq $true -and
        $id.Name -ieq "$env:COMPUTERNAME\Hero$Role" -and $id.User.Value -ceq $lab.$Role -and
        !$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) -and
        $env:USERPROFILE -ieq "C:\Users\Hero$Role" -and
        [Environment]::GetFolderPath('UserProfile') -ieq $env:USERPROFILE) 'Unexpected token, role, profile or incomplete deployment'
    Require ((Get-FileHash "$GameRoot\Wulin.exe").Hash -ceq 'BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174' -and
        (Get-FileHash "$GameRoot\UnityCrashHandler64.exe").Hash -ceq $lab.CrashHash -and
        (Get-FileHash "$GameRoot\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll").Hash -ceq $lab.Plugin) 'Deployment hash mismatch'
    Confirm-NetworkPolicy $lab.Id $Role $GameRoot
    'HERO_DESKTOP_POLICY_OK'
    exit 0
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
