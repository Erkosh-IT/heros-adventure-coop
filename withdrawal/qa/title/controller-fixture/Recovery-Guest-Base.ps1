param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag,[ValidateSet('deploy','export','menus','click','save','cut','seedforest','waitready','preforest','restoreforest')][string]$Mode)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/recovery-lab.json")){throw 'Guest-only recovery QA'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Nonloopback adapter up'}
$d="C:\HeroDual\$Role";$other=if($Role -ceq 'Host'){'Join'}else{'Host'}
$b="$d/BepInEx";$out="C:\HeroResults";$slot="C:\Users\Hero$Role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
trap{$_|Out-String|Set-Content "$out/operation-$Tag-$Role-$Mode-error.txt";exit 1}
function RoleProcess{
    $deadline=[datetime]::UtcNow.AddSeconds(45)
    do{
        $p=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$d\Wulin.exe")
        if($p.Count -eq 1 -or $Mode -ne 'menus'){break}
        Start-Sleep -Milliseconds 450
    }while([datetime]::UtcNow -lt $deadline)
    if($p.Count -ne 1){throw "Expected one isolated $Role process"}
    $p[0]
}
function State($id){
    Get-Content "$b/LogOutput.log" |Where-Object {$_ -match "COLLECTIBLE QA state utc=\S+ pid=$id "}|Select-Object -Last 1
}
function AwaitNative($id,[int]$seconds=90){
    $until=[datetime]::UtcNow.AddSeconds($seconds)
    do{
        $s=State $id
        if($s -match 'map=(?:1301|1400) grid=\(.+?\) item=\d+ count=\d+ story=False control=True building=\d+ name=\S+ exact=True picked=(?:True|False)'){return $s}
        Start-Sleep -Milliseconds 600
    }while([datetime]::UtcNow -lt $until)
    throw "No controllable verified native read in $Role PID $id (last=$s)"
}
if($Mode -eq 'deploy'){
    if(Test-Path "$PSScriptRoot/legacy-$Tag.json"){
        $legacy=Get-Content "$PSScriptRoot/legacy-$Tag.json" -Raw|ConvertFrom-Json
        $staged=Get-Content "$PSScriptRoot/collectible-candidate.json" -Raw|ConvertFrom-Json
        if($legacy.Candidate -cne '6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350' -or
            $staged.Candidate -cne $legacy.Candidate -or $staged.Previous -cne $legacy.From -or
            $legacy.From -cne (Get-Content "$PSScriptRoot/candidate92.json" -Raw|ConvertFrom-Json).Candidate){throw 'Unrecognized retired candidate transition'}
        & "$PSScriptRoot/Deploy-Collectible.ps1"
        return
    }
    & "$PSScriptRoot/Deploy92-Guest.ps1"
    if(Test-Path "$PSScriptRoot/Navigate-Guest.ps1"){
        foreach($side in 'Host','Join'){& "$PSScriptRoot/Navigate-Guest.ps1" -Action install -Role $side}
    }
    if(Test-Path "$PSScriptRoot/relay-$Tag.json"){
        $a=Get-Content "$PSScriptRoot/relay-$Tag.json" -Raw|ConvertFrom-Json
        if($a.Action -eq 'start'){& "$PSScriptRoot/Control-CheckpointRelay.ps1" -Action start -Label $a.Label -Object $a.Object -ProofRole $a.ProofRole}
        elseif($a.Action -eq 'stop'){& "$PSScriptRoot/Control-CheckpointRelay.ps1" -Action stop -Label $a.Label}
        else{throw 'Unexpected relay command'}
    }
    return
}
if($Mode -eq 'export'){
    if(Test-Path "$PSScriptRoot/partial-raw-$Tag.json"){
        $spec=Get-Content "$PSScriptRoot/partial-raw-$Tag.json" -Raw|ConvertFrom-Json
        $probe="$PSScriptRoot/Read-PartialDiskGuest.ps1"
        if($Role -cne 'Host' -or (Get-FileHash $probe).Hash -cne $spec.ProbeSHA256){throw 'Unexpected raw disk probe'}
        & $probe -Tag $Tag
        return
    }
    . "$PSScriptRoot/SlotFiles.ps1"
    $dest=[IO.Directory]::CreateDirectory("$out/qa-$Tag-$Role").FullName
    $process=Get-Content (Get-ChildItem "$d/process-*.json"|Sort-Object LastWriteTimeUtc|Select-Object -Last 1).FullName -Raw|ConvertFrom-Json
    if($process.Account -cne "Hero$Role" -or $process.Profile -cne "C:\Users\Hero$Role"){throw 'Wrong exported role'}
    @{Tag=$Tag;Role=$Role;PID=$process.PID;Profile=$process.Profile;Attempt=$process.Attempt;StartedUtc=$process.StartedUtc
        CandidateSHA256=(Get-FileHash "$b/plugins/HerosAdventureCoop.Diagnostics.dll").Hash
        ObserverSHA256=(Get-FileHash "$b/plugins/HerosAdventureCoop.QA.CollectibleObserver.dll").Hash
    }|ConvertTo-Json|Set-Content "$dest/build.json"
    foreach($n in @(([int]$process.Attempt-1),[int]$process.Attempt)){
        if($n -lt 1 -or !(Test-Path "$d/exit-$n.txt")){continue}
        $archive=[IO.Directory]::CreateDirectory("$dest/exits").FullName
        Copy-Item "$d/exit-$n.txt","$d/process-$n.json" -Destination $archive
    }
    foreach($dir in 'coop-pickup','coop-collectibles','coop-checkpoints','coop-recovery','coop-pickup-v2'){
        if(!(Test-Path "$b/$dir")){continue}
        foreach($f in Get-ChildItem "$b/$dir" -File -Filter '*.json' -Recurse){
            $name=Join-Path $dest $f.FullName.Substring($b.Length+1);[void][IO.Directory]::CreateDirectory((Split-Path $name));Copy-Item $f.FullName $name
        }
    }
    foreach($f in Get-ChildItem $b -Filter 'collectible-qa*' -File|Where-Object {$_.Name -like "*-$Tag-*.png" -or $_.Name -like 'collectible-qa.cut-*.txt'}){Copy-Item $f.FullName $dest}
    $slots=@(GetSlotMembers $slot | ForEach-Object {@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash $_.FullName).Hash;ModifiedUtc=$_.LastWriteTimeUtc.ToString('o')}})
    if($slots.Count -ne 16){throw 'Incomplete native Save0'}
    $slots|ConvertTo-Json|Set-Content "$dest/slot.json"
    return
}
function OpenRoleSlot([ValidateSet('Open-Checkpoint','Open-Checkpoint92')]$titleScript){
    # Unity can replace its startup window during the first title render.
    # Each attempt reacquires the handle for the same isolated PID.
    for($n=0;$n -lt 4;$n++){
        if($p.HasExited){throw 'Game exited while waiting for its title window'}
        if($titleScript -ceq 'Open-Checkpoint92' -and (Test-Path "$b/qa-load-$($p.Id).request.consumed")){return}
        $titleLog="$out/title-$Tag-$Role-$n.txt"
        $shell="$env:windir/System32/WindowsPowerShell/v1.0/powershell.exe"
        $title=Start-Process $shell -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\$titleScript.ps1 -Role $Role" -WindowStyle Hidden -Wait -PassThru -RedirectStandardError $titleLog -RedirectStandardOutput "$titleLog.out"
        if($title.ExitCode -eq 0){return}
        if($n -ge 3 -or !(Select-String -LiteralPath $titleLog -Pattern 'Window unavailable|Both game windows required|Wrong foreground window' -Quiet)){
            throw "Title navigation failed; inspect $titleLog"
        }
        Start-Sleep -Seconds 6
    }
}
if($Mode -eq 'restoreforest'){& "$PSScriptRoot/Restore-ApproachGuest.ps1" -Tag $Tag;return}
if($Mode -eq 'seedforest'){& "$PSScriptRoot/Forest-WalkGuest.ps1" -Role $Role -Tag $Tag;return}
$p=RoleProcess
if($Mode -eq 'menus'){
    if((Test-Path "$PSScriptRoot/use-navigator.txt") -and (Test-Path "$b/plugins/HerosAdventureCoop.QA.CheckpointNavigator.dll")){
        $map=(Get-Content "$PSScriptRoot/nav-map.txt" -Raw).Trim()
        if($map -cnotin '1301','1400'){throw 'Unknown navigation map'}
        foreach($side in $Role,$other){
            $game="C:\HeroDual\$side"
            $clients=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$game\Wulin.exe")
            if($clients.Count -ne 1){continue}
            $id=$clients[0].Id
            $started=$clients[0].StartTime.ToUniversalTime()
            foreach($suffix in 'request','request.consumed'){
                $marker="$game/BepInEx/qa-load-$id.$suffix"
                if((Test-Path -LiteralPath $marker -PathType Leaf) -and (Get-Item -LiteralPath $marker).LastWriteTimeUtc -lt $started){
                    [IO.File]::Move($marker,"$marker.before-$($started.Ticks)")
                }
            }
            if((Test-Path "$game/BepInEx/qa-load-$id.request") -or (Test-Path "$game/BepInEx/qa-load-$id.request.consumed")){continue}
            if(Test-Path "$game/BepInEx/plugins/HerosAdventureCoop.QA.CheckpointNavigator.dll"){
                & "$PSScriptRoot/Navigate-Guest.ps1" -Action load -Role $side -Map $map
            }
        }
        $deadline=[datetime]::UtcNow.AddSeconds(12)
        while([datetime]::UtcNow -lt $deadline -and !(Test-Path "$b/qa-load-$($p.Id).request.consumed")){Start-Sleep -Milliseconds 500}
        if(!(Test-Path "$b/qa-load-$($p.Id).request.consumed")){OpenRoleSlot 'Open-Checkpoint92'}
        AwaitNative $p.Id 140
        return
    }
    $until=[datetime]::UtcNow.AddSeconds(100)
    do{
        $p.Refresh()
        if($p.MainWindowHandle -and (Select-String -LiteralPath "$b/LogOutput.log" -Pattern 'Chainloader startup complete' -Quiet -ErrorAction SilentlyContinue)){break}
        Start-Sleep -Milliseconds 500
    }while([datetime]::UtcNow -lt $until)
    $last=State $p.Id
    if(!$last -or $last -notmatch 'control=True'){OpenRoleSlot 'Open-Checkpoint'}
    AwaitNative $p.Id;return
}
if($Mode -eq 'waitready'){
    AwaitNative $p.Id
    if(Test-Path "$PSScriptRoot/legacy-cut-$Tag.json"){
        $cut=Get-Content "$PSScriptRoot/legacy-cut-$Tag.json" -Raw|ConvertFrom-Json
        if($cut.Role -cne $Role -or $cut.PID -ne $p.Id -or $cut.Before -cnotmatch '^\d{3}$'){throw 'Unexpected legacy cut coordinates'}
        & "$PSScriptRoot/Cut-CommittedGuest.ps1" -WinnerPID $p.Id -Winner $Role -Key '1301/11' -Before $cut.Before
        return
    }
    if(Test-Path "$PSScriptRoot/partial-$Tag.json"){
        $cut=Get-Content "$PSScriptRoot/partial-$Tag.json" -Raw|ConvertFrom-Json
        $script="$PSScriptRoot/Cut-PartialSaveGuest.ps1"
        if($cut.Role -cne $Role -or $cut.PID -ne $p.Id -or (Get-FileHash $script).Hash -cne $cut.WatcherSHA256){throw 'Wrong D2 watcher or sacrificial process'}
        $watcher=Start-Process "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Cut-PartialSaveGuest.ps1 -Winner $Role -WinnerPID $($p.Id)"
        $until=[datetime]::UtcNow.AddSeconds(45)
        while(!(Test-Path "$out/partial-save-$Role-$($p.Id)-ready.json")){
            if($watcher.HasExited -or [datetime]::UtcNow -gt $until){throw 'D2 watcher did not arm'}
            Start-Sleep -Milliseconds 250
        }
    }
    if($Role -ceq 'Host' -and (Test-Path "$PSScriptRoot/release-$Tag.json")){
        $relay=Get-Content "$PSScriptRoot/release-$Tag.json" -Raw|ConvertFrom-Json
        & "$PSScriptRoot/Control-CheckpointRelay.ps1" -Action release -Label $relay.Label
    }
    return
}
if($Mode -eq 'click'){& "$PSScriptRoot/Click-Observed92.ps1" -Role $Role;return}
if($Mode -eq 'save' -or $Mode -eq 'preforest'){
    $s=AwaitNative $p.Id
    if($Mode -eq 'preforest' -and $s -notmatch 'map=1400 grid=\(34, 6, 0\) item=27103 count=0 .*picked=False'){throw 'Expected original uncollected bush approach'}
    if($Mode -eq 'save' -and $s -notmatch 'picked=True'){throw 'Expected native collected state before manual save'}
    # Use the validated menu and native-slot UI, synchronously, inside the role process.
    & "$PSScriptRoot/Save92-Guest.ps1" -Role $Role -Tag $Tag
    if($Mode -eq 'preforest'){
        . "$PSScriptRoot/SlotFiles.ps1"
        $dest=[IO.Directory]::CreateDirectory("$out/approach-$Tag-$Role/Save0").FullName
        $members=@(GetSlotMembers $slot)
        if($members.Count -ne 16 -or !(Test-Path "$out/native-save-$Role-$($p.Id)-$Tag.json")){throw 'Incomplete ordinary approach save'}
        $manifest=foreach($f in $members){
            $hash=(Get-FileHash $f.FullName).Hash
            $to=Join-Path $dest $f.Name
            Copy-Item -LiteralPath $f.FullName -Destination $to
            if((Get-FileHash $to).Hash -cne $hash){throw 'Approach changed during capture'}
            [pscustomobject]@{File=$f.Name;SHA256=$hash;Bytes=$f.Length}
        }
        $manifest|ConvertTo-Json|Set-Content "$out/approach-$Tag-$Role/manifest.json"
    }
    return
}
if($Mode -eq 'cut'){
    $spec=Get-Content "$PSScriptRoot/cut-$Tag.json" -Raw|ConvertFrom-Json
    $pin=(Get-FileHash "$b/plugins/HerosAdventureCoop.Diagnostics.dll").Hash
    $s=AwaitNative $p.Id
    if($spec.Role -cne $Role -or $spec.PID -ne $p.Id -or $spec.Candidate -cne $pin -or
        $spec.Map -notin 1301,1400 -or $s -notmatch "map=$($spec.Map) .* item=$($spec.Item) count=$($spec.Count) .* picked=$($spec.Picked) "){throw 'Unexpected pre-cut native state or process'}
    if([string]::IsNullOrWhiteSpace($spec.ExpectedLog) -or !(Select-String -LiteralPath "$b/LogOutput.log" -Pattern $spec.ExpectedLog -SimpleMatch -Quiet)){throw 'Expected transaction witness missing'}
    $witness=@{Tag=$Tag;Role=$Role;PID=$p.Id;Observed=$s;ExpectedLog=$spec.ExpectedLog;Candidate=$pin;Utc=[datetime]::UtcNow.ToString('o');MapSHA256=(Get-FileHash "$slot/SaveObjectMapManager.save").Hash;TeamSHA256=(Get-FileHash "$slot/SaveObjectPlayerTeam.save").Hash}
    $bytes=[Text.Encoding]::UTF8.GetBytes(($witness|ConvertTo-Json))
    $file=[IO.FileStream]::new("$out/cut-$Tag-$Role-$($p.Id).json",[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read,4096,[IO.FileOptions]::WriteThrough)
    try{$file.Write($bytes,0,$bytes.Length);$file.Flush($true)}finally{$file.Dispose()}
    $p.Kill();if(!$p.WaitForExit(10000)){throw 'Requested cut failed'}
    Start-Sleep -Milliseconds 750;return
}
throw "Unsupported action $Mode"



