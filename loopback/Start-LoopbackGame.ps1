[CmdletBinding()]
param([ValidateSet('InspectNetwork','Check','Authorize','Launch')][string]$Action = 'Check')
$ErrorActionPreference = 'Stop'
$root = 'C:\HeroCoop070'
$game = "$root\game"
$permit = "$root\evidence\loopback-permit.json"
$generationFile = "$root\evidence\loopback-policy-generation.txt"
$pluginHash = '82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566'
$adminSid = [Security.Principal.SecurityIdentifier]::new('S-1-5-32-544')

function Assert-ProtectedPath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected reparse point: $Path" }
    $acl = Get-Acl -LiteralPath $Path
    $trusted = @('S-1-5-18',$adminSid.Value)
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $trusted) { throw "Untrusted owner: $Path" }
    $write = [int64][Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership' -bor 0x50000000
    foreach ($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Value -notin $trusted -and
            ([int64]$rule.FileSystemRights -band $write)) { throw "Untrusted write permission: $Path" }
    }
}

function Assert-IsolatedSnapshot($Adapters,$Interfaces,$Addresses,$Routes,[int[]]$LoopIndices) {
    # Use the OS loopback indexes and address family, independent of localized adapter names.
    if (!$LoopIndices -or $LoopIndices -contains 0) { throw 'No usable Windows loopback interface index.' }
    $down = @()
    foreach ($nic in $Adapters) {
        if ($nic.InterfaceIndex -in $LoopIndices -and [int]$nic.InterfaceType -eq 24) { continue }
        if ($nic.AdminStatus -eq 'Down' -or $nic.Status -in 'Disabled','Disconnected','Not Present') {
            $down += $nic.InterfaceIndex
            continue
        }
        # Windows can report a hidden NDIS filter Up even though it has no usable IP stack.
        # Hardware, visible virtual uplinks and any filter with IP state remain subject to the gate.
        if ($nic.Hidden -eq $true -and $nic.Virtual -eq $true -and $nic.HardwareInterface -eq $false) {
            $ix = $nic.InterfaceIndex
            if (!@($Interfaces | Where-Object { $_.InterfaceIndex -eq $ix -and $_.ConnectionState -ne 'Disconnected' }).Count -and
                !@($Addresses | Where-Object InterfaceIndex -eq $ix).Count -and
                !@($Routes | Where-Object InterfaceIndex -eq $ix).Count) { continue }
        }
        throw "Disconnect or disable the non-loopback adapter '$($nic.Name)' (status $($nic.Status))."
    }
    $loopConnected = $false
    foreach ($ipif in $Interfaces) {
        if ($ipif.InterfaceIndex -in $LoopIndices -and $ipif.ConnectionState -eq 'Connected' -and $ipif.AddressFamily -eq 'IPv4') {
            $loopConnected = $true
        }
        if ($ipif.InterfaceIndex -notin $LoopIndices -and $ipif.ConnectionState -ne 'Disconnected') {
            throw "Non-loopback IP interface $($ipif.InterfaceAlias) is $($ipif.ConnectionState)."
        }
    }
    if (!$loopConnected) { throw 'No connected IPv4 loopback interface in the active IP interface table.' }
    $hasLocal = $false
    foreach ($addr in $Addresses) {
        $ip = [Net.IPAddress]::Parse($addr.IPAddress)
        if ($addr.InterfaceIndex -in $down -and $addr.InterfaceIndex -notin $LoopIndices) {
            $bytes = $ip.GetAddressBytes()
            $linkLocal = $ip.IsIPv6LinkLocal -or ($bytes.Length -eq 4 -and $bytes[0] -eq 169 -and $bytes[1] -eq 254)
            # Even link-local addresses require the disconnected interface checks above
            # and the independent usable-route check below.
            if ($linkLocal) { continue }
        }
        if ($addr.InterfaceIndex -notin $LoopIndices -or ![Net.IPAddress]::IsLoopback($ip)) {
            throw "Unexpected active IP assignment $($addr.IPAddress) on $($addr.InterfaceAlias)."
        }
        if ($addr.IPAddress -eq '127.0.0.1' -and $addr.AddressState -eq 'Preferred') { $hasLocal = $true }
    }
    if (!$hasLocal) { throw 'No preferred OS loopback address 127.0.0.1.' }
    $hasRoute = $false
    foreach ($route in $Routes) {
        if ($route.InterfaceIndex -in $down -and $route.InterfaceIndex -notin $LoopIndices -and $route.State -eq 'Dead') {
            continue
        }
        if ($route.InterfaceIndex -notin $LoopIndices -or $route.DestinationPrefix -in '0.0.0.0/0','::/0' -or
            $route.NextHop -notin '0.0.0.0','::','127.0.0.1','::1') {
            throw "Unexpected active route $($route.DestinationPrefix) on $($route.InterfaceAlias)."
        }
        if ($route.DestinationPrefix -in '127.0.0.0/8','127.0.0.1/32') { $hasRoute = $true }
    }
    if (!$hasRoute) { throw 'Windows loopback route unavailable.' }
}

function Assert-LocalNetwork([switch]$Inspect) {
    $net = [Net.NetworkInformation.NetworkInterface]
    $indices = @($net::LoopbackInterfaceIndex)
    if ([Net.Sockets.Socket]::OSSupportsIPv6) { $indices += $net::IPv6LoopbackInterfaceIndex }
    $adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction Stop)
    $interfaces = @(Get-NetIPInterface -IncludeAllCompartments -PolicyStore ActiveStore -ErrorAction Stop)
    $addresses = @(Get-NetIPAddress -IncludeAllCompartments -PolicyStore ActiveStore -ErrorAction Stop)
    $routes = @(Get-NetRoute -IncludeAllCompartments -PolicyStore ActiveStore -ErrorAction Stop)
    if ($Inspect) {
        $adapters | Select-Object Name,InterfaceIndex,InterfaceType,Status,AdminStatus,Hidden |
            Format-Table -AutoSize | Out-Host
        $interfaces | Where-Object { $_.InterfaceIndex -notin $indices -and $_.ConnectionState -ne 'Disconnected' } |
            Select-Object InterfaceAlias,InterfaceIndex,AddressFamily,ConnectionState | Format-Table -AutoSize | Out-Host
        $addresses | Where-Object { $_.InterfaceIndex -notin $indices } |
            Select-Object InterfaceAlias,InterfaceIndex,IPAddress,AddressState | Format-Table -AutoSize | Out-Host
        $routes | Where-Object { $_.InterfaceIndex -notin $indices -or $_.DestinationPrefix -in '0.0.0.0/0','::/0' } |
            Group-Object InterfaceAlias | Select-Object @{n='ActiveRoutes';e={$_.Count}},Name | Format-Table -AutoSize | Out-Host
    }
    Assert-IsolatedSnapshot $adapters $interfaces $addresses $routes $indices
}

function Get-SaveProfile($sid) {
    $key = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid"
    $profileDir = [Environment]::ExpandEnvironmentVariables((Get-ItemPropertyValue $key ProfileImagePath))
    if ($profileDir -ne $env:USERPROFILE -or [Environment]::GetFolderPath('LocalApplicationData') -ne "$profileDir\AppData\Local" -or
        $env:HERO_COOP_VISUAL_SMOKE -or $env:DOORSTOP_DISABLE) { throw 'Unexpected Windows profile or loader environment.' }
    $saves = "$profileDir\AppData\LocalLow\DefaultCompany"
    $stamp = "$profileDir\AppData\Local\HeroCoop070-first-launch"
    foreach ($path in $profileDir,"$profileDir\AppData","$profileDir\AppData\Local","$profileDir\AppData\LocalLow",$saves,$stamp,"$saves\Wulin","$saves\WulinBackup") {
        if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Redirected save/profile path: $path"
        }
    }
    if ((Test-Path -LiteralPath $stamp) -and (Get-Content -LiteralPath $stamp -Raw).Trim() -ne $sid) {
        throw 'First-launch stamp belongs to another account.'
    }
    foreach ($path in "$saves\Wulin","$saves\WulinBackup") {
        if (!(Test-Path -LiteralPath $path)) { continue }
        if (!(Test-Path -LiteralPath $stamp) -and (Get-ChildItem -LiteralPath $path -Force)) {
            throw 'Existing game data on first use. Use a fresh test profile.'
        }
        if (Get-ChildItem -LiteralPath $path -Recurse -Force -Attributes ReparsePoint) { throw 'Redirected entry in test saves.' }
    }
    return $profileDir
}

if ($Action -eq 'InspectNetwork') {
    Assert-LocalNetwork -Inspect
    Write-Output 'PASS adapter, address and route inventory permits a loopback-only test. No settings changed.'
    return
}
if ($PSScriptRoot -ne "$root\loopback-tools") { throw 'Use the staged administrator-owned loopback launcher.' }
foreach ($path in $root,$PSScriptRoot,$PSCommandPath,"$root\tools","$root\tools\Deploy-TestCopy.ps1",
    "$PSScriptRoot\Set-LoopbackFirewall.ps1","$root\evidence",$generationFile) { Assert-ProtectedPath $path }
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$admin = [Security.Principal.WindowsPrincipal]::new($identity).IsInRole($adminSid)
$player = Get-LocalUser -Name HeroCoopPlayer
if ($Action -eq 'Authorize') {
    if (!$admin) { throw 'Run Authorize from an elevated administrator session.' }
} elseif ($admin -or $identity.User.Value -ne $player.SID.Value) {
    throw 'Run Check and Launch interactively as the non-elevated HeroCoopPlayer account.'
}
if (Get-Process Wulin -ErrorAction SilentlyContinue) { throw 'Exit Wulin before starting a loopback test.' }
Assert-LocalNetwork
$build = & "$root\tools\Deploy-TestCopy.ps1" -Action Verify -Role Host
if ($build.Status -ne 'PASS' -or $build.PluginHash -ne $pluginHash -or $build.GameRoot -ne $game) {
    throw 'Direct-copy build verification failed.'
}

# The firewall helper must invalidate this protected file before modifying the rules.
# Holding a read handle denies replacement for the duration of the test.
$lock = [IO.File]::Open($generationFile,'Open','Read','Read')
try {
    $generation = (Get-Content -LiteralPath $generationFile -Raw).Trim()
    if (!$generation) { throw 'Missing active loopback firewall generation.' }
    if ($Action -eq 'Authorize') {
        $health = Get-MpComputerStatus
        if (!$health.AntivirusEnabled -or !$health.RealTimeProtectionEnabled -or
            (Get-ItemPropertyValue 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name EnableLUA) -ne 1) {
            throw 'Defender Antivirus, real-time protection and UAC must be active.'
        }
        & "$PSScriptRoot\Set-LoopbackFirewall.ps1" -Action Verify | Out-Host
        Assert-LocalNetwork
        if (Test-Path -LiteralPath $permit) { Assert-ProtectedPath $permit }
        [pscustomobject]@{ Scope='LOOPBACK_ONLY'; Role='Host'; Address='127.0.0.1'; Port=32181
            MachineId=$build.MachineId; StageHash=$build.StageHash; PluginHash=$pluginHash; PlayerSID=$player.SID.Value
            Generation=$generation; CheckedUtc=[DateTimeOffset]::UtcNow.ToString('o') } |
            ConvertTo-Json | Set-Content -LiteralPath $permit -Encoding UTF8
        $acl = Get-Acl -LiteralPath $permit
        $acl.SetOwner($adminSid)
        Set-Acl -LiteralPath $permit -AclObject $acl
        Assert-ProtectedPath $permit
        Write-Output 'PASS local stage, effective loopback firewall, and offline adapter checks; authorization valid for 15 minutes.'
        return
    }
    Assert-ProtectedPath $permit
    $receipt = Get-Content -LiteralPath $permit -Raw | ConvertFrom-Json
    $age = [DateTimeOffset]::UtcNow - [DateTimeOffset]::Parse($receipt.CheckedUtc)
    if ($age.TotalMinutes -lt 0 -or $age.TotalMinutes -gt 15 -or $receipt.Scope -ne 'LOOPBACK_ONLY' -or
        $receipt.Role -ne 'Host' -or $receipt.Address -ne '127.0.0.1' -or $receipt.Port -ne 32181 -or
        $receipt.Generation -ne $generation -or $receipt.PlayerSID -ne $identity.User.Value -or
        $receipt.MachineId -ne $build.MachineId -or $receipt.StageHash -ne $build.StageHash -or $receipt.PluginHash -ne $pluginHash) {
        throw 'Obtain a fresh administrator authorization for this loopback build and policy.'
    }
    $profileDir = Get-SaveProfile $identity.User.Value
    Assert-LocalNetwork
    if ($Action -eq 'Check') { Write-Output 'PASS local-only game launch prerequisites. No game launched.'; return }
    $cfg = "$game\BepInEx\config\local.herosadventure.coop.diagnostics.cfg"
    $run = [guid]::NewGuid().ToString('N')
    $previousIsolation = $env:HERO_COOP_ISOLATION_ROOT
    $process = $null
    $invalid = $false
    try {
        $token = [guid]::NewGuid().ToString('N')
        @('[RemoteVisual]','Enabled = false','','[Network]','Mode = Host','IPv4 = 127.0.0.1','Port = 32181',"SessionToken = $token") |
            Set-Content -LiteralPath $cfg -Encoding UTF8
        $env:HERO_COOP_ISOLATION_ROOT = $profileDir
        $stamp = "$profileDir\AppData\Local\HeroCoop070-first-launch"
        if (!(Test-Path -LiteralPath $stamp)) { Set-Content -LiteralPath $stamp -Value $identity.User.Value }
        $unity = "$root\logs\Unity-loopback-$run.log"
        Assert-LocalNetwork
        $process = Start-Process -FilePath "$game\Wulin.exe" -WorkingDirectory $game -ArgumentList @(
            '--unhollowed-path',"$root\runtime",'-screen-fullscreen','0','-screen-width','960','-screen-height','540','-logFile',$unity
        ) -PassThru
        $null = $process.Handle
        Write-Host 'Loopback Host running. Start the localhost simulator separately as HeroCoopPlayer.'
        while (!$process.WaitForExit(3000)) {
            if ($invalid) { continue }
            try { Assert-LocalNetwork }
            catch {
                $invalid = $true
                Write-Warning "Isolation check failed during this run. Exit the game normally. The loopback firewall remains active. $($_.Exception.Message)"
            }
        }
        if ($invalid) { throw "Run invalid: network isolation changed or could not be checked. Exit code $($process.ExitCode)." }
        if ($process.ExitCode -ne 0) { throw "Game exited abnormally with code $($process.ExitCode). Log: $unity" }
        Write-Output "Game exited normally. Loopback Unity log: $unity"
    } finally {
        # Keep the temporary token and policy lease while a launched process is still alive.
        if ($process -and !$process.HasExited) { $process.WaitForExit() }
        $env:HERO_COOP_ISOLATION_ROOT = $previousIsolation
        @('[RemoteVisual]','Enabled = false','','[Network]','Mode = Off','SessionToken =') | Set-Content -LiteralPath $cfg -Encoding UTF8
        if ($process) { $process.Dispose() }
    }
} finally { $lock.Dispose() }
