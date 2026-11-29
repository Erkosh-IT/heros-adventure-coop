[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
      [ValidatePattern('^[0-9a-f]{32}$')][string]$RunId=[guid]::NewGuid().ToString('N'),
      [ValidateRange(20,1200)][int]$TimeoutSeconds=240)
$ErrorActionPreference='Stop'
$env:PSModulePath=[IO.Path]::Combine([Environment]::SystemDirectory,'WindowsPowerShell','v1.0','Modules')
$root="C:\HeroDual\$Role"
$roleProfile="C:\Users\Hero$Role"
$shell="$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
function Require-RolePath([string]$Name,[string]$Actual,[string]$Expected){
    if($Actual -ine $Expected){throw "$Name mismatch for role [$Role]: actual=[$Actual] expected=[$Expected]"}
}
Require-RolePath 'Launcher directory' $PSScriptRoot 'C:\HeroDual\Control'
Require-RolePath 'LocalApplicationData' ([Environment]::GetFolderPath('LocalApplicationData')) "$roleProfile\AppData\Local"
Require-RolePath 'ApplicationData' ([Environment]::GetFolderPath('ApplicationData')) "$roleProfile\AppData\Roaming"
$policy=@(& $shell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PSScriptRoot\Verify-DesktopPolicy.ps1" -Role $Role -GameRoot $root)
if($LASTEXITCODE -ne 0 -or $policy.Count -ne 1 -or $policy[0] -cne 'HERO_DESKTOP_POLICY_OK'){throw 'Role policy verification failed'}
$lab=Get-Content "$PSScriptRoot\deployment.json" -Raw|ConvertFrom-Json
$evidence="$roleProfile\AppData\Local\HeroCoop097"
$run="$evidence\launch-$RunId"
foreach($p in $roleProfile,"$roleProfile\AppData","$roleProfile\AppData\Local",$evidence){
    if((Test-Path -LiteralPath $p) -and ((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Linked evidence or profile path $p"}
}
[void][IO.Directory]::CreateDirectory($evidence)
$lock=[IO.File]::Open("$evidence\active.lock",'OpenOrCreate','ReadWrite','None')
try {
    if(Get-CimInstance Win32_Process -Filter "Name='Wulin.exe'"|Where-Object ExecutablePath -ieq "$root\Wulin.exe"){throw 'The role already has a running game'}
    [void](New-Item -ItemType Directory -Path $run)
    $env:HERO_COOP_DESKTOP_SCOPE='1'
    $env:HERO_COOP_ISOLATION_ROOT=$roleProfile
    $env:HERO_COOP_VISUAL_SMOKE=$null
    $game=$null
    $requested=$false
    $forced=$false
    $timedOut=$false
    try {
        $game=Start-Process -FilePath "$root\Wulin.exe" -WorkingDirectory $root -ArgumentList "-screen-fullscreen 0 -screen-width 960 -screen-height 540 -runInBackground -logFile $run\unity.log" -PassThru
        $null=$game.Handle
        [ordered]@{RunId=$RunId;Role=$Role;SID=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;PID=$game.Id;
            StartedUtc=$game.StartTime.ToUniversalTime().ToString('o');Executable="$root\Wulin.exe";Plugin=$lab.Plugin}|
            ConvertTo-Json|Set-Content -LiteralPath "$run\process.json"
        $timer=[Diagnostics.Stopwatch]::StartNew()
        while(!$game.WaitForExit(500)){
            $stop="$run\stop.txt"
            $requested=(Test-Path -LiteralPath $stop -PathType Leaf) -and ([IO.File]::ReadAllText($stop).Trim() -ceq $RunId)
            $timedOut=$timer.Elapsed.TotalSeconds -ge $TimeoutSeconds
            if($requested -or $timedOut){break}
        }
    } finally {
        if($game){
            if(!$game.HasExited){
                [void]$game.CloseMainWindow()
                if(!$game.WaitForExit(15000) -and !$game.HasExited){$game.Kill();$forced=$true;$game.WaitForExit()}
            }
            [ordered]@{RunId=$RunId;Role=$Role;PID=$game.Id;ExitCode=$game.ExitCode;Requested=$requested;Forced=$forced;
                TimedOut=$timedOut;EndedUtc=[datetime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content -LiteralPath "$run\exit.json"
            if(Test-Path -LiteralPath "$root\BepInEx\LogOutput.log"){Copy-Item -LiteralPath "$root\BepInEx\LogOutput.log" -Destination "$run\BepInEx.log"}
            $game.Dispose()
        }
    }
} finally { $lock.Dispose() }
