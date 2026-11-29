[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$CandidateHash,
      [PSCredential]$HostCredential,[PSCredential]$JoinCredential,
      [ValidateRange(60,900)][int]$TimeoutSeconds=180)
$ErrorActionPreference='Stop'
$pin=$CandidateHash.ToUpperInvariant()
$dev=Split-Path $PSScriptRoot
$build=Get-Content "$dev/desktop-build/bin/build.json" -Raw|ConvertFrom-Json
if($build.SHA256 -cne $pin -or $build.Target -cne 'desktop' -or
   (Get-FileHash "$dev/desktop-build/bin/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin){throw 'Incorrect desktop candidate'}
$creds=@{Host=$HostCredential;Join=$JoinCredential}
foreach($role in 'Host','Join'){
    $account="$env:COMPUTERNAME\Hero$role"
    if(!$creds[$role]){$creds[$role]=Get-Credential -UserName $account -Message "Standard test account for $role"}
    if(!$creds[$role] -or $creds[$role].UserName -ine $account){throw "Expected $account"}
}
$workerPin=(Get-FileHash "$PSScriptRoot/Observe-Role.ps1").Hash
$supervisorPin=(Get-FileHash "$dev/desktop/Start-DesktopRole.ps1").Hash
$runId=[guid]::NewGuid().ToString('N')
$out=[IO.Directory]::CreateDirectory("$(Split-Path $dev)/build/desktop-smoke-$runId").FullName
$workers=@{};$ready=@{};$closed=@{};$pending=@{};$errors=@{}
$result=[ordered]@{RunId=$runId;SHA256=$pin;Status='FAIL';Scope='Live title-screen stash and withdrawal negotiation';Ready=$ready;Close=$closed}
function Start-Worker($role){
    $s=[Diagnostics.ProcessStartInfo]::new()
    $s.FileName=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $lifetime=$TimeoutSeconds+30
    $s.Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File C:\HeroDual\Control\Observe-Role.ps1 -Role $role -RunId $runId -Pin $pin -SupervisorPin $supervisorPin -WorkerPin $workerPin -Lifetime $lifetime"
    if($s.FileName.Length+$s.Arguments.Length+4 -gt 1024){throw 'Role worker exceeds the credentialed Windows command-line limit'}
    $s.WorkingDirectory="$env:WINDIR\System32"
    $s.UserName="Hero$role";$s.Domain=$env:COMPUTERNAME;$s.Password=$creds[$role].Password
    $s.LoadUserProfile=$true;$s.UseShellExecute=$false;$s.CreateNoWindow=$true
    $s.RedirectStandardOutput=$s.RedirectStandardError=$s.RedirectStandardInput=$true
    return [Diagnostics.Process]::Start($s)
}
try{
    foreach($role in 'Host','Join'){
        $p=Start-Worker $role
        $workers[$role]=$p
        $errors[$role]=$p.StandardError.ReadToEndAsync()
        $pending[$role]=$p.StandardOutput.ReadLineAsync()
    }
    $deadline=[datetime]::UtcNow.AddSeconds($TimeoutSeconds+15)
    while($ready.Count -lt 2 -and [datetime]::UtcNow -lt $deadline){
        foreach($role in 'Host','Join'){
            if($ready.ContainsKey($role) -or !$pending[$role].IsCompleted){continue}
            $line=$pending[$role].Result
            if(!$line){throw "Role worker exited before readiness: $role"}
            $event=$line|ConvertFrom-Json
            if($event.Event -cne 'Ready' -or $event.RunId -cne $runId -or $event.Role -cne $role -or $event.Plugin -cne $pin){throw "$role refused readiness: $($event.Error)"}
            $ready[$role]=$event
        }
        if($ready.Count -lt 2){Start-Sleep -Milliseconds 250}
    }
    if($ready.Count -ne 2){throw 'Timed out before both real clients negotiated'}
    $h=$ready.Host;$j=$ready.Join
    if($h.PID -eq $j.PID -or $h.SID -eq $j.SID -or $h.Session -cne $j.Session -or $h.Campaign -cne $j.Campaign -or
        $h.Rows -ne $j.Rows -or $h.Revision -ne $j.Revision){throw 'Role or shared authoritative session mismatch'}
}catch{$result.Error=$_.Exception.Message}
finally{
    foreach($role in @($workers.Keys)){
        try{$workers[$role].StandardInput.WriteLine('stop');$workers[$role].StandardInput.Close()}catch{}
    }
    foreach($role in @($workers.Keys)){
        $p=$workers[$role]
        try{
            if(!$p.WaitForExit(1000*($TimeoutSeconds+80))){throw 'Role supervisor timeout; inspect its native watchdog'}
            # A failure or timeout on the other role may leave this role's first line pending.
            $tail=$p.StandardOutput.ReadToEnd()
            foreach($line in ($tail -split '\r?\n' | Where-Object {$_})){
                $event=$line|ConvertFrom-Json
                if($event.Event -ceq 'Closed'){$closed[$role]=$event}
            }
            [IO.File]::WriteAllText("$out/$role-stderr.txt",[string]$errors[$role].Result)
            $c=$closed[$role]
            if(!$c -or $c.Exit.RunId -cne $runId -or $c.Exit.Role -cne $role -or $c.Exit.ExitCode -ne 0 -or
                !$c.Exit.Requested -or $c.Exit.Forced -or $c.Exit.TimedOut -or $c.LogSHA256 -notmatch '^[0-9A-F]{64}$' -or
                $c.UnitySHA256 -notmatch '^[0-9A-F]{64}$' -or ($ready[$role] -and $c.Exit.PID -ne $ready[$role].PID)){
                throw 'Expected normal requested native process exit and both logs'
            }
        }catch{$result["Cleanup$role"]=$_.Exception.Message}finally{$p.Dispose()}
    }
    if(!$result.Contains('Error') -and !$result.Contains('CleanupHost') -and !$result.Contains('CleanupJoin') -and $closed.Count -eq 2){$result.Status='PASS'}
    $result|ConvertTo-Json -Depth 8|Set-Content "$out/result.json" -Encoding UTF8
    Write-Host "$($result.Status) desktop smoke $out/result.json"
}
if($result.Status -cne 'PASS'){throw "Desktop smoke incomplete; see $out/result.json"}


