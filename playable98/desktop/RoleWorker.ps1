[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('Host','Join')][string]$Role,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$Pin)
$ErrorActionPreference='Stop'
$env:PSModulePath=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\Modules'
$control='C:\HeroDual\Control'
$game="C:\HeroDual\$Role"
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
$profile=[Environment]::GetFolderPath('UserProfile')
$slot="$profile\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
$roleRun=$null;$super=$null;$launch=$null;$seeded=$false
function Unlinked($path){
    for($n=[IO.FileInfo]::new([IO.Path]::GetFullPath($path));$null -ne $n;){
        if((Test-Path -LiteralPath $n.FullName) -and ((Get-Item -LiteralPath $n.FullName -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Linked path $n"}
        $parent=Split-Path -Parent $n.FullName
        if(!$parent){break}
        $n=[IO.DirectoryInfo]::new($parent)
    }
}
function SlotRows{
    @(Get-ChildItem -LiteralPath $slot -Force | Sort-Object Name | ForEach-Object{
        if($_.PSIsContainer -or $_.Name -notmatch '^SaveObject\w+\.save$' -or $_.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected native slot member'}
        [pscustomobject]@{File=$_.Name;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash}
    })
}
function Seed{
    if($seeded -or $super){throw 'Already seeded or active'}
    if(Get-CimInstance Win32_Process -Filter "Name='Wulin.exe'" | Where-Object ExecutablePath -ieq "$game\Wulin.exe"){throw 'Role game already active'}
    Unlinked $slot
    $source="$PSScriptRoot\seed"
    $mf="$source\manifest.json";Unlinked $mf
    if((Get-FileHash $mf).Hash -cne 'DD220DA07E25553919E616CB3120557F226C8849F9D929284BC333A12171B987'){throw 'Unknown seed manifest'}
    $rows=@((Get-Content $mf -Raw|ConvertFrom-Json).Members|Where-Object Role -ceq $Role)
    if($rows.Count -ne 16 -or @($rows.File|Sort-Object -Unique).Count -ne 16){throw 'Invalid seed inventory'}
    $cfg=Get-Content -LiteralPath "$game\BepInEx\config\local.herosadventure.coop.diagnostics.cfg"
    $setting=@($cfg | Where-Object {$_ -cmatch '^CampaignId = (.+)$'})
    if($setting.Count -ne 1){throw 'Missing unique campaign ID'}
    $campaign=[guid]::Parse($setting[0].Substring(13)).ToString('N')
    $store="$game\BepInEx\coop-stash-v098\$campaign"
    if((Test-Path -LiteralPath "$store.lock") -or (Test-Path -LiteralPath "$store.bin")){
        if(!(Test-Path -LiteralPath $slot) -or (Compare-Object $rows @(SlotRows) -Property File,SHA256)){throw 'Existing campaign: refusing to overwrite its current native save'}
        $script:seeded=$true
        return @{Slot=@(SlotRows);Existing=$true}
    }
    $parent=Split-Path $slot;$unique=[guid]::NewGuid().ToString('N')
    $temp="$parent\seed98-$unique";$backup="$parent\Save0-before98-$unique"
    [void][IO.Directory]::CreateDirectory($temp)
    foreach($row in $rows){
        if($row.File -notmatch '^SaveObject\w+\.save$'){throw 'Invalid seed member'}
        $src="$source\$Role\$($row.File)"; Unlinked $src
        [IO.File]::Copy($src,"$temp\$($row.File)",$false)
        if((Get-FileHash "$temp\$($row.File)").Hash -cne $row.SHA256){throw 'Wrong seed member'}
    }
    if(Test-Path -LiteralPath $slot){[IO.Directory]::Move($slot,$backup)}
    try{[IO.Directory]::Move($temp,$slot)}catch{if(Test-Path -LiteralPath $backup){[IO.Directory]::Move($backup,$slot)}; throw}
    $script:seeded=$true
    @{Slot=@(SlotRows);Backup=$(if(Test-Path $backup){$backup})}
}
function Boot{
    if(!$seeded -or $super){throw 'Unexpected launch state'}
    $script:launch=[guid]::NewGuid().ToString('N')
    $script:roleRun="$profile\AppData\Local\HeroCoop097\launch-$launch"
    $shell=Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
    $script:super=Start-Process $shell -ArgumentList "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File $control\Start-DesktopRole.ps1 -Role $Role -RunId $launch -TimeoutSeconds 1200" -WorkingDirectory $control -WindowStyle Hidden -PassThru
    $until=[datetime]::UtcNow.AddMinutes(2)
    while(!(Test-Path "$roleRun/process.json")){if($super.HasExited -or [datetime]::UtcNow -gt $until){throw 'Role launch failed'}; Start-Sleep -Milliseconds 300}
    $proof=Get-Content "$roleRun/process.json" -Raw|ConvertFrom-Json
    if($proof.Plugin -cne $Pin -or $proof.SID -cne $identity.User.Value -or $proof.RunId -cne $launch){throw 'Role launch proof mismatch'}
    $proof
}
function CloseGame{
    if(!$super){throw 'Game absent'}
    [IO.File]::WriteAllText("$roleRun/stop.txt",$launch)
    if(!$super.WaitForExit(50000)){throw 'Role supervisor timeout'}
    $exitRow=Get-Content "$roleRun/exit.json" -Raw|ConvertFrom-Json
    $super.Dispose();$script:super=$null
    if(!$exitRow.Requested -or $exitRow.Forced -or $exitRow.ExitCode -ne 0){throw 'Game did not exit normally'}
    $exitRow
}
function Observe($action){
    $read=& "$PSScriptRoot/Send-Action98.ps1" -Role $Role -Action $action -CandidateHash $Pin
    $shot="$profile\AppData\Local\HeroCoopQA98\$($read.Nonce).png"
    if($read.Screenshot -ine $shot){throw 'Unexpected screenshot path'}
    Unlinked $shot
    $logs=@(Get-Content "$game/BepInEx/LogOutput.log" | Where-Object {$_ -cmatch 'STASH98 (SAVED|APPLIED|LOADED|FINAL|COMPLETE|RESERVE|REQUEST|COMMIT|HELD|HOLD|ARMED)'})
    try{$files=@(SlotRows)}catch{$files=@()}
    @{Readback=$read;Shot=[Convert]::ToBase64String([IO.File]::ReadAllBytes($shot));Log=@($logs|ForEach-Object {[string]::Copy($_)});Slot=$files}
}
try{
    $deployment=Get-Content "$control/deployment.json" -Raw|ConvertFrom-Json
    $principal=[Security.Principal.WindowsPrincipal]::new($identity)
    if($PSScriptRoot -ine "$control\Playable98" -or $principal.IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator) -or
       $profile -ine "C:\Users\Hero$Role" -or $deployment.$Role -cne $identity.User.Value -or $deployment.Plugin -cne $Pin -or !$deployment.Ready){throw 'Unexpected worker deployment'}
    while($null -ne ($op=[Console]::ReadLine())){
        try{
            switch($op){
                'seed' {$result=Seed}
                'boot' {$result=Boot}
                'stop' {$result=CloseGame}
                'quit' {return}
                default {if($op -cnotin 'load','open','close','deposit','withdraw','snapshot'){throw 'Unknown action'};$result=Observe $op}
            }
            [Console]::WriteLine((@{Ok=$true;Data=$result}|ConvertTo-Json -Depth 8 -Compress))
        }catch{[Console]::WriteLine((@{Ok=$false;Error=$_.Exception.Message}|ConvertTo-Json -Compress))}
    }
}finally{if($super -and !$super.HasExited){CloseGame|Out-Null}}
