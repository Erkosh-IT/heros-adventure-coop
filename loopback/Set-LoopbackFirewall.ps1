[CmdletBinding()]
param([ValidateSet('Plan','Apply','Verify','Rollback')][string]$Action = 'Plan')
$ErrorActionPreference = 'Stop'
$root = 'C:\HeroCoop070'
$group = 'HeroCoop070 local simulator'
$tag = 'Private HeroCoop070 loopback validation'
$external = @('0.0.0.0-127.0.0.0','127.0.0.2-255.255.255.255','::/0')
$rules = @(
    foreach ($direction in 'Inbound','Outbound') {
        foreach ($exe in 'Wulin','UnityCrashHandler64') {
            @{ Name="HeroLoop070-$exe-$direction"; Program="$root\game\$exe.exe"; Direction=$direction
               RemoteAddress=if ($exe -eq 'Wulin') { $external } else { 'Any' } }
        }
    }
)
if ($Action -eq 'Plan') {
    $rules | ForEach-Object { [pscustomobject]($_ + @{Action='Block'; Protocol='Any'; Profile='Any'}) }
    return
}
if ($PSScriptRoot -ne "$root\loopback-tools" -or
    !([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run the staged script in an administrator console.' }
. "$root\tools\Direct-Evidence.ps1"
foreach ($path in $root,"$root\evidence",$PSScriptRoot,$PSCommandPath) { Assert-DirectTrustedPath $path }
function Get-Owned([string]$store) {
    $argsFilter = @{PolicyStore=$store; All=$true}
    if ($store -eq 'ActiveStore') { $argsFilter.TracePolicyStore=$true }
    $names = @($rules | ForEach-Object { $_.Name })
    foreach ($rule in Get-NetFirewallRule @argsFilter) {
        if ($rule.Group -ne $group -and $rule.Name -notin $names) { continue }
        if ($rule.Group -ne $group -or $rule.Name -notin $names -or $rule.Description -ne $tag) { throw 'Rule identity collision.' }
        $rule
    }
}
function Compare-Address($value) {
    (@($value | ForEach-Object {
        if ($_ -eq '::-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff') { '::/0' } else { [string]$_ }
    }) | Sort-Object) -join '|'
}
if ($Action -in 'Apply','Rollback') {
    if (Get-Process -Name Wulin,UnityCrashHandler64 -ErrorAction SilentlyContinue) { throw 'Close the game and crash handler first.' }
    $epochFile = "$root\evidence\loopback-policy-generation.txt"
    if (Test-Path -LiteralPath $epochFile) { Assert-DirectTrustedPath $epochFile }
    [guid]::NewGuid().ToString('N') | Set-Content -LiteralPath $epochFile -Encoding ASCII
    $acl = Get-Acl -LiteralPath $epochFile
    $acl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
    Set-Acl -LiteralPath $epochFile -AclObject $acl
}
if ($Action -eq 'Rollback') {
    foreach ($rule in Get-Owned PersistentStore) { Remove-NetFirewallRule -Name $rule.Name -PolicyStore PersistentStore }
    if (@(Get-Owned ActiveStore).Count) { throw 'Loopback firewall rules remain active.' }
    'PASS loopback firewall rollback'
    return
}
if ((Get-Service MpsSvc).Status -ne 'Running' -or (Get-Service BFE).Status -ne 'Running') { throw 'Firewall services unavailable.' }
$profiles = @(Get-NetFirewallProfile -PolicyStore ActiveStore)
if ($profiles.Count -ne 3) { throw 'Firewall profiles unavailable.' }
foreach ($p in $profiles) {
    if ($p.Enabled -ne 'True' -or $p.AllowLocalFirewallRules -eq 'False' -or
        @($p.DisabledInterfaceAliases | Where-Object { $_ -and $_ -ne 'NotConfigured' }).Count) { throw 'Firewall profile excludes local enforcement.' }
}
foreach ($filter in Get-NetFirewallSecurityFilter -PolicyStore ActiveStore -All | Where-Object OverrideBlockRules -eq $true) {
    if (Get-NetFirewallRule -AssociatedNetFirewallSecurityFilter $filter | Where-Object { $_.Enabled -eq 'True' -and $_.Action -eq 'Allow' }) {
        throw 'An authenticated firewall bypass requires review.'
    }
}
if ($Action -eq 'Apply' -and !@(Get-Owned PersistentStore).Count) {
    foreach ($spec in $rules) {
        New-NetFirewallRule @spec -Group $group -Description $tag -DisplayName $spec.Name -Action Block -Enabled True -Profile Any -PolicyStore PersistentStore | Out-Null
    }
}
$active = @(Get-Owned ActiveStore)
if ($active.Count -ne $rules.Count) { throw 'Missing or partial policy. With game closed use Rollback, then Apply.' }
foreach ($spec in $rules) {
    $r = @($active | Where-Object Name -eq $spec.Name)
    if ($r.Count -ne 1 -or $r[0].PrimaryStatus -ne 'OK' -or $r[0].PolicyStoreSourceType -ne 'Local' -or
        $r[0].Profile -ne 'Any' -or $r[0].Enabled -ne 'True' -or $r[0].Action -ne 'Block' -or $r[0].Direction -ne $spec.Direction -or
        ($r[0].EnforcementStatus -join ',') -notmatch '^(Full|1)(,(Full|1))*$') { throw "Ineffective rule $($spec.Name)" }
    $addr = $r | Get-NetFirewallAddressFilter
    $port = $r | Get-NetFirewallPortFilter
    $security = $r | Get-NetFirewallSecurityFilter
    $app = $r | Get-NetFirewallApplicationFilter
    if ([Environment]::ExpandEnvironmentVariables($app.Program) -ne $spec.Program -or
        (Compare-Address $addr.RemoteAddress) -ne (Compare-Address $spec.RemoteAddress) -or $addr.LocalAddress -ne 'Any' -or
        $port.Protocol -notin 'Any','256' -or $port.LocalPort -ne 'Any' -or $port.RemotePort -ne 'Any' -or
        ($r | Get-NetFirewallInterfaceFilter).InterfaceAlias -ne 'Any' -or
        ($r | Get-NetFirewallInterfaceTypeFilter).InterfaceType -ne 'Any' -or
        ($r | Get-NetFirewallServiceFilter).Service -notin 'Any','',$null -or $security.LocalUser -notin 'Any','',$null -or
        $security.RemoteUser -notin 'Any','',$null -or $security.RemoteMachine -notin 'Any','',$null) { throw "Restricted or altered filter $($spec.Name)" }
}
'PASS effective scoped firewall policy for the game and crash handler'
