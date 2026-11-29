[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
      [Parameter(Mandatory)][ValidatePattern('^S-1-5-21-(\d+-){3}\d+$')][string]$ExpectedSid)
$ErrorActionPreference='Stop'
$env:PSModulePath=[IO.Path]::Combine([Environment]::SystemDirectory,'WindowsPowerShell','v1.0','Modules')
$id=[Security.Principal.WindowsIdentity]::GetCurrent()
$profilePath=[Environment]::GetFolderPath('UserProfile')
if($PSCommandPath -ine 'C:\HeroDual\Control\Initialize-DesktopProfile.ps1' -or
    $id.User.Value -cne $ExpectedSid -or $id.Name -ine "$env:COMPUTERNAME\Hero$Role" -or
    [Security.Principal.WindowsPrincipal]::new($id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) -or
    $profilePath -ine "C:\Users\Hero$Role" -or $env:USERPROFILE -ine $profilePath -or
    [Environment]::GetFolderPath('LocalApplicationData') -ine "$profilePath\AppData\Local" -or
    [Environment]::GetFolderPath('ApplicationData') -ine "$profilePath\AppData\Roaming"){exit 67}
exit 0
