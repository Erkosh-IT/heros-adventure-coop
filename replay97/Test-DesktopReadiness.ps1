# Read-only check for the native withdrawal write path on the physical desktop.
[CmdletBinding()]
param([ValidateSet('Offline','Desktop')][string]$Target='Offline')
$ErrorActionPreference = 'Stop'
$blockers = [Collections.Generic.List[string]]::new()
$manifestPath = if ($Target -eq 'Offline') { "$PSScriptRoot/bin/build.json" } else { "$PSScriptRoot/desktop-build/bin/build.json" }
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$adapters = @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and
        $_.GetIPProperties().UnicastAddresses.Count -gt 0
})
if ($Target -eq 'Offline' -and $adapters.Count) { $blockers.Add('The offline stash writer refuses active addressed non-loopback interfaces.') }
foreach ($role in 'Host','Join') {
    $identity = "Hero$role"
    $account = Get-LocalUser -Name $identity -ErrorAction SilentlyContinue
    $profile = if ($account) { Get-CimInstance Win32_UserProfile -Filter "SID='$($account.SID.Value)'" }
    if (!$account -or !$account.Enabled -or !$profile -or $profile.LocalPath -ine "C:\Users\$identity") {
        $blockers.Add("Missing enabled $identity identity with its own initialized role profile.")
    }
    $root = "C:\HeroDual\$role"
    foreach ($file in @(
        @{Path="$root\Wulin.exe"; Hash='BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174'},
        @{Path="$root\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll"; Hash=$manifest.SHA256}
    )) {
        if (!(Test-Path -LiteralPath $file.Path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $file.Path).Hash -ne $file.Hash) {
            $blockers.Add("Missing or mismatched role file $($file.Path)")
        }
    }
}
[pscustomobject]@{
    Candidate = $manifest.SHA256
    NativeWritePrerequisitesPresent = $blockers.Count -eq 0
    Blockers = @($blockers.ToArray())
    Scope = 'Prerequisites only. Deployment integrity, outbound policy and standard-account execution require separate verification before launch.'
} | ConvertTo-Json
if ($blockers.Count) { exit 2 }
