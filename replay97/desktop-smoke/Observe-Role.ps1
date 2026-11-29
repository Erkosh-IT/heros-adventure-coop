# Worker body is passed to the role token through an encoded command. No repository access required.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
      [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{32}$')][string]$RunId,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Pin,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$SupervisorPin,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$WorkerPin,
      [Parameter(Mandatory)][ValidateRange(90,930)][int]$Lifetime)
$ErrorActionPreference='Stop'
$env:PSModulePath=[IO.Path]::Combine([Environment]::SystemDirectory,'WindowsPowerShell','v1.0','Modules')
if($PSCommandPath -ine 'C:\HeroDual\Control\Observe-Role.ps1' -or (Get-FileHash -LiteralPath $PSCommandPath).Hash -cne $WorkerPin){throw 'Unrecognized role observer'}
$root="C:\HeroDual\$role"
$control='C:\HeroDual\Control'
$run="C:\Users\Hero$role\AppData\Local\HeroCoop097\launch-$runId"
$exe="$root\Wulin.exe"
$plugin="$root\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll"
$log="$root\BepInEx\LogOutput.log"
$supervisor=$null
function Emit($data){[Console]::Out.WriteLine(($data|ConvertTo-Json -Depth 5 -Compress));[Console]::Out.Flush()}
function Require($ok,$why){if(!$ok){throw $why}}
function ReadLog{
    $stream=[IO.File]::Open($log,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try{$reader=[IO.StreamReader]::new($stream);try{return $reader.ReadToEnd()}finally{$reader.Dispose()}}finally{$stream.Dispose()}
}
function Find-Handshake([string]$raw,[string]$prior,[string]$role){
    $line=@([regex]::Matches($raw,"WITHDRAW NEGOTIATED role=$role session=([0-9a-f]{32}) ready=(True|False)"))
    if(!$line.Count -or $line[-1].Groups[2].Value -cne 'True'){return}
    $session=$line[-1].Groups[1].Value
    if($session -ceq ('0'*32) -or $prior.Contains($session)){return}
    $status=[regex]::Matches($raw,"STASH VIEW role=$role campaign=([0-9a-f]{32}) session=([0-9a-f]{32}) connected=(True|False) revision=([^\s]+) rows=([^\s]+) fault=([^\r\n]*)")
    if(!$status.Count){return}
    $state=$status[$status.Count-1]
    if($state.Groups[2].Value -cne $session -or $state.Groups[3].Value -cne 'True' -or $state.Groups[6].Value.Trim() -or $state.Groups[4].Value -notmatch '^\d+$' -or $state.Groups[5].Value -notmatch '^\d+$'){return}
    [pscustomobject]@{Session=$session;Campaign=$state.Groups[1].Value;Revision=$state.Groups[4].Value;Rows=$state.Groups[5].Value;Negotiated=$line[-1].Value;StashView=$state.Value}
}
try{
    $id=[Security.Principal.WindowsIdentity]::GetCurrent()
    $lab=Get-Content "$control/deployment.json" -Raw|ConvertFrom-Json
    Require ($lab.Schema -ceq 'hero-desktop-097' -and $lab.Ready -and $lab.Plugin -ceq $pin -and $lab.$role -ceq $id.User.Value) 'Unapproved identity or deployment'
    Require ($id.Name -ieq "$env:COMPUTERNAME\Hero$role" -and !([Security.Principal.WindowsPrincipal]::new($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) 'Worker must use its standard role'
    Require ((Get-FileHash -LiteralPath $plugin).Hash -ceq $pin) 'Plugin hash mismatch'
    Require ((Get-FileHash -LiteralPath "$control/Start-DesktopRole.ps1").Hash -ceq $supervisorPin) 'Installed role launcher differs from reviewed build'
    Require (!(Test-Path $run)) 'Run identity already exists'
    $stdin=[Console]::OpenStandardInput()
    $stopByte=New-Object byte[] 1
    $stop=$stdin.ReadAsync($stopByte,0,1)
    $prior=ReadLog
    # No gameplay commands are sent. A clean, empty campaign can negotiate at the title screen.
    $shell="$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
    $argsLine="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File $control\Start-DesktopRole.ps1 -Role $role -RunId $runId -TimeoutSeconds $lifetime"
    $supervisor=Start-Process $shell -ArgumentList $argsLine -WorkingDirectory $control -WindowStyle Hidden -PassThru
    $expires=[DateTime]::UtcNow.AddSeconds($lifetime-30)
    $ready=$false
    while(!$supervisor.HasExited -and !$stop.IsCompleted -and [DateTime]::UtcNow -lt $expires){
        Start-Sleep -Milliseconds 450
        if(!(Test-Path "$run/process.json") -or !(Test-Path $log)){continue}
        $raw=ReadLog
        $match=Find-Handshake $raw $prior $role
        if(!$match){continue}
        $process=Get-Content "$run/process.json" -Raw|ConvertFrom-Json
        $live=Get-Process -Id $process.PID -ErrorAction Stop
        $info=Get-CimInstance Win32_Process -Filter "ProcessId=$($process.PID)"
        Require ($process.RunId -ceq $runId -and $process.Role -ceq $role -and $process.SID -ceq $id.User.Value -and $process.Plugin -ceq $pin -and $live.Path -ieq $exe -and $info.ParentProcessId -eq $supervisor.Id -and $live.StartTime.ToUniversalTime().ToString('o') -ceq $process.StartedUtc) 'Live PID, parent, start time or executable mismatch'
        Require ((Invoke-CimMethod -InputObject $info -MethodName GetOwnerSid).Sid -ceq $id.User.Value) 'Wulin process owner mismatch'
        Require ($raw.Contains("Loading [Hero's Adventure Co-op Diagnostics 0.9.7]") -and $raw.Contains('Chainloader startup complete') -and $raw.Contains("WITHDRAW READY mode=$role")) 'Loader/withdrawal startup missing'
        Emit ([ordered]@{Event='Ready';Role=$role;SID=$process.SID;PID=$process.PID;Parent=$info.ParentProcessId;StartedUtc=$process.StartedUtc;RunId=$runId;Plugin=$pin;Session=$match.Session;Campaign=$match.Campaign;Revision=$match.Revision;Rows=$match.Rows;Negotiated=$match.Negotiated;StashView=$match.StashView;Evidence=$run})
        $ready=$true
        # EOF or any input releases the supervised game. The supervisor independently enforces its time limit.
        while(!$stop.IsCompleted -and !$supervisor.HasExited -and [DateTime]::UtcNow -lt $expires){Start-Sleep -Milliseconds 200}
        break
    }
    Require $ready 'New simultaneous live stash/withdrawal session evidence missing before exit or timeout'
}catch{
    Emit @{Event='Failed';Role=$role;Error=$_.Exception.Message}
    $global:LASTEXITCODE=1
}finally{
    if($supervisor){
        $expiry=[DateTime]::UtcNow.AddSeconds($lifetime+25)
        while(!$supervisor.HasExited -and [DateTime]::UtcNow -lt $expiry){
            if(Test-Path "$run/process.json"){
                [IO.File]::WriteAllText("$run/stop.txt",$runId)
                break
            }
            Start-Sleep -Milliseconds 300
        }
        if(!$supervisor.WaitForExit(22000)){
            Emit @{Event='CleanupFailed';Role=$role;Error='Supervisor still running; its native watchdog remains active'}
        }elseif(Test-Path "$run/exit.json"){
            $end=Get-Content "$run/exit.json" -Raw|ConvertFrom-Json
            Emit @{Event='Closed';Role=$role;Exit=$end;LogSHA256=$(if(Test-Path "$run/BepInEx.log"){(Get-FileHash "$run/BepInEx.log").Hash});UnitySHA256=$(if(Test-Path "$run/unity.log"){(Get-FileHash "$run/unity.log").Hash})}
        }else{Emit @{Event='CleanupFailed';Role=$role;Error='No native process exit evidence'}}
        $supervisor.Dispose()
    }
}



