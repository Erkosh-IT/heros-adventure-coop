$ErrorActionPreference='Stop'
$out='C:\HeroResults';$root='C:\HeroDual'
if($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\HeroSmoke'){throw 'Windows Sandbox required'}
function Note($s){
    $line="$([datetime]::UtcNow.ToString('o')) $s" + [Environment]::NewLine
    # A mapped-folder reader can briefly hold a Windows sharing lock.
    for($retry=0; ; $retry++){
        try{
            $stream=[IO.File]::Open("$out/events.txt",[IO.FileMode]::Append,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite)
            break
        }catch [IO.IOException]{
            if($retry -ge 15){throw}
            Start-Sleep -Milliseconds 100
        }
    }
    try{$bytes=[Text.Encoding]::UTF8.GetBytes($line);$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
}
$roles='Host','Join';$creds=@{};$attempt=@{Host=0;Join=0}
function Launch($role){
    $attempt[$role]++
    $args="-NoProfile -ExecutionPolicy Bypass -File C:\HeroDual\Player.ps1 -Role $role -Attempt $($attempt[$role])"
    $wrapper=Start-Process -FilePath "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $args -WorkingDirectory "$root\$role" -Credential $creds[$role] -LoadUserProfile -WindowStyle Hidden -PassThru
    Note "$role wrapper=$($wrapper.Id) attempt=$($attempt[$role])"
}
function Client($role){
    $row=Get-Content "$root\$role\process-$($attempt[$role]).json" -Raw|ConvertFrom-Json
    $p=Get-Process -Id $row.PID
    if($p.Path -ne "$root\$role\Wulin.exe"){throw "Wrong $role process"}
    $p
}
function Evidence($role,$tag){
    $d="$root\$role"
    foreach($name in "process-$($attempt[$role]).json","unity-$($attempt[$role]).log","exit-$($attempt[$role]).txt","player-error-$($attempt[$role]).txt",'slot-restored.json','BepInEx\LogOutput.log','BepInEx\coop-diagnostics\hook-report.json'){
        if(Test-Path "$d\$name"){Copy-Item -LiteralPath "$d\$name" -Destination "$out\$tag-$role-$(Split-Path $name -Leaf)" -Force}
    }
    $frames=Join-Path $d 'BepInEx\coop-diagnostics\character-qa'
    $launchFile="$d\process-$($attempt[$role]).json"
    if((Test-Path -LiteralPath $frames) -and (Test-Path -LiteralPath $launchFile)){
        $launchUtc=[DateTimeOffset]::Parse((Get-Content -LiteralPath $launchFile -Raw|ConvertFrom-Json).StartedUtc).UtcDateTime
        $dest=[IO.Directory]::CreateDirectory("$out/character-$role-$($attempt[$role])")
        foreach($frame in Get-ChildItem -LiteralPath $frames -File){
            if($frame.Extension -in '.png','.json','.jsonl','.csv' -and $frame.Length -le 16MB -and $frame.LastWriteTimeUtc -ge $launchUtc){
                Copy-Item -LiteralPath $frame.FullName -Destination (Join-Path $dest.FullName $frame.Name) -Force
            }
        }
    }
    if(Test-Path "$d\process-$($attempt[$role]).json"){
        $p=Get-Process -Id (Get-Content "$d\process-$($attempt[$role]).json" -Raw|ConvertFrom-Json).PID -ErrorAction SilentlyContinue
        if($p -and $p.Path -eq "$d\Wulin.exe"){
            @(Get-NetUDPEndpoint -OwningProcess $p.Id -ErrorAction SilentlyContinue |Select-Object LocalAddress,LocalPort,OwningProcess)|ConvertTo-Json | Set-Content "$out\$tag-$role-udp.json"
        }
    }
}
function CloseGame($role){
    $p=Client $role;$null=$p.Handle;$asked=$p.CloseMainWindow()
    if(!$asked -or !$p.WaitForExit(20000)){throw "$role did not close normally"}
    Start-Sleep -Milliseconds 500;Note "$role WM_CLOSE exit=$($p.ExitCode)"
}
try{
    if((Test-Path $root) -or @(Get-ChildItem $out -Force).Count){throw 'Fresh sandbox required'}
    $up=@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count})
    if($up.Count){throw 'Non-loopback networking active'}
    Note 'offline preflight passed'
    [void](New-Item -ItemType Directory $root)
    Copy-Item 'C:\HeroSmoke\Player.ps1' $root
    if(Test-Path 'C:\HeroSmoke\test-slots'){
        Copy-Item -LiteralPath 'C:\HeroSmoke\test-slots' -Destination (Join-Path $root 'test-slots') -Recurse
        Copy-Item -LiteralPath 'C:\HeroSmoke\SlotFiles.ps1','C:\HeroSmoke\Restore-TestSlot.ps1' -Destination $root
    }
    . 'C:\HeroSmoke\UI.ps1'
    . 'C:\HeroSmoke\Character-Actions.ps1'
    $release=Get-Content 'C:\HeroSmoke\character-release.json' -Raw|ConvertFrom-Json
    $manifest=Get-Content 'C:\HeroSmoke\files.json' -Raw|ConvertFrom-Json
    $token=[guid]::NewGuid().ToString('N')
    foreach($role in $roles){
        $user="Hero$role";$pw=ConvertTo-SecureString ([guid]::NewGuid().ToString('N')+'!Gh7') -AsPlainText -Force
        $u=New-LocalUser -Name $user -Password $pw
        $users=Get-LocalGroup -SID 'S-1-5-32-545'
        if($u.SID.Value -notin @(Get-LocalGroupMember -Group $users|ForEach-Object {$_.SID.Value})){Add-LocalGroupMember -Group $users -Member $user}
        $creds[$role]=[pscredential]::new("$env:COMPUTERNAME\$user",$pw)
        $d="$root\$role";[void](New-Item -ItemType Directory $d)
        & icacls.exe $d /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' ("*"+$u.SID.Value+':(OI)(CI)M') |Out-Null
        if($LASTEXITCODE){throw 'ACL failure'}
        foreach($e in $manifest){
            $dest=Join-Path $d $e.File;[void][IO.Directory]::CreateDirectory((Split-Path $dest))
            Copy-Item -LiteralPath (Join-Path C:\HeroInput $e.File) -Destination $dest
            if((Get-FileHash -LiteralPath $dest).Hash -ne $e.SHA256){throw "Bad $role file $($e.File)"}
        }
        foreach($sub in 'patchers','plugins','config'){[void][IO.Directory]::CreateDirectory("$d\BepInEx\$sub")}
        $plugin="$d\BepInEx\plugins\HerosAdventureCoop.Diagnostics.dll";Copy-Item 'C:\HeroPlugin\HerosAdventureCoop.Diagnostics.dll' $plugin
        if($release.SHA256 -notmatch '^[0-9A-F]{64}$' -or (Get-FileHash -LiteralPath $plugin).Hash -ne $release.SHA256 -or [Reflection.AssemblyName]::GetAssemblyName($plugin).Version -ne [version]'0.8.0.0'){throw 'Wrong 0.8.0 release'}
        $diamond=([bool]$release.DebugDiamond).ToString().ToLowerInvariant()
        @('[RemoteVisual]','Enabled = false','[RemoteCharacter]',"DebugDiamond = $diamond",'Diagnostics = true','[Network]',"Mode = $role",'IPv4 = 127.0.0.1','Port = 32181',"SessionToken = $token")|Set-Content "$d\BepInEx\config\local.herosadventure.coop.diagnostics.cfg" -Encoding ascii
        Note "$role verified $($manifest.Count) files plus 0.8.0 SHA256=$($release.SHA256) DebugDiamond=$diamond; user=$user sid=$($u.SID.Value)"
    }
    Start-Service seclogon
    foreach($role in $roles){Launch $role}
    $until=(Get-Date).AddMinutes(50)
    for($i=1;(Get-Date) -lt $until;){
        $id='{0:D3}' -f $i;$file="C:\HeroCommands\$id.txt"
        if(!(Test-Path $file)){Start-Sleep -Milliseconds 180;continue}
        $i++
        try{
            foreach($line in (Get-Content $file)){
                $part=$line.Split(' ');$role=$part[0];$verb=$part[1];if($role -notin $roles){throw 'Unexpected role'}
                Note "$id $line"
                switch($verb){
                    'info' {Evidence $role $id}
                    'shot' {Picture (Client $role) "$out\$id-$role.png"}
                    'burst' {CaptureBurst (Client $role) "$out\$id-$role"}
                    'performance' {MeasureGame (Client $role) "$out\$id-$role-performance.json"}
                    'newgame' {StartNewCharacter (Client $role) "$out\$id-$role"}
                    'opening' {PlayOpening (Client $role) "$out\$id-$role"}
                    'click' {ClickGame (Client $role) $part[2] $part[3]}
                    'key' {KeyGame (Client $role) $part[2] $part[3]}
                    'wait' {Start-Sleep -Milliseconds ([math]::Min(10000,[math]::Max(0,[int]$part[2])))}
                    'close' {CloseGame $role;Evidence $role $id}
                    'restart' {if(Get-Process -Name Wulin -ErrorAction SilentlyContinue|Where-Object Path -eq "$root\$role\Wulin.exe"){throw 'Already running'};Launch $role}
                    'end' {foreach($r in $roles){try{CloseGame $r}catch{Note $_};Evidence $r $id};'finished'|Set-Content "$out/done.txt";return}
                    default {throw 'Unknown QA action'}
                }
            }
            'OK'|Set-Content "$out/$id.status"
        }catch{$_.Exception.Message|Set-Content "$out/$id.status"}
    }
    throw 'Test time expired'
}catch{Note "BLOCKED $($_.Exception.Message) at $($_.InvocationInfo.ScriptLineNumber)"}finally{
    foreach($r in $roles){try{Evidence $r 'final'}catch{}}
    & "$env:windir\system32\shutdown.exe" /s /t 5
}
