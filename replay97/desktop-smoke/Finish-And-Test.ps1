# Complete the owned desktop deployment and reuse the two local secure prompts for QA.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$CandidateHash,
      [Parameter(Mandatory)][string]$ResumeDeploymentId,
      [Parameter(Mandatory)][string]$ResumeHostSid,
      [Parameter(Mandatory)][string]$ResumeJoinSid)
$ErrorActionPreference = 'Stop'
$env:PSModulePath = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\Modules'
$roles = @{}
try {
    foreach ($role in 'Host','Join') {
        $user = "$env:COMPUTERNAME\Hero$role"
        $password = Read-Host "Enter the EXISTING password for $user" -AsSecureString
        if (!$password.Length) { throw "Empty password for $user" }
        $roles[$role] = [pscredential]::new($user,$password)
    }
    $creds = @{HostCredential=$roles.Host; JoinCredential=$roles.Join}
    & "$PSScriptRoot/../desktop/Manage-Desktop.ps1" -Action Repin -CandidateHash $CandidateHash `
        -ResumeDeploymentId $ResumeDeploymentId -ResumeHostSid $ResumeHostSid -ResumeJoinSid $ResumeJoinSid @creds
    # Run-DesktopSmoke spawns each worker under the supplied standard identity.
    & "$PSScriptRoot/Run-DesktopSmoke.ps1" -CandidateHash $CandidateHash -TimeoutSeconds 600 @creds
} finally {
    foreach ($cred in $roles.Values) { $cred.Password.Dispose() }
}
