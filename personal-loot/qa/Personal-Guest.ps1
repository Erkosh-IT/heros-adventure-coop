param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag,[string]$Mode)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Disposable guest required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.3 disposable personal loot' -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
    }).Count){throw 'Offline personal-loot lab required'}
$bot='HerosAdventureCoop.QA.PersonalLootBot.dll'
$hash='31DCF871151F50E939DC974D3050ED4146EB1BE68A49436ED75EC072622511E3'
if($Mode -ceq 'deploy'){
    if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Stop both games before adding QA bot'}
    foreach($side in 'Host','Join'){
        $plugins="C:\HeroDual\$side\BepInEx\plugins"
        if((Get-FileHash "$plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate -or
            (Get-FileHash "$PSScriptRoot/$bot").Hash -cne $hash){throw 'Release or QA pin mismatch'}
        if((Test-Path "$plugins/$bot") -and (Get-FileHash "$plugins/$bot").Hash -ceq '9603297D20610734295A1EB3B1EC036F7D7533C6EDD68E6B10547CF850770F9A'){[IO.File]::Move("$plugins/$bot","$plugins/$bot.old-2")}
        if(!(Test-Path "$plugins/$bot")){Copy-Item "$PSScriptRoot/$bot" $plugins}
        if((Get-FileHash "$plugins/$bot").Hash -cne $hash){throw 'Unknown installed QA plugin'}
    }
    if(Test-Path "$PSScriptRoot/ForestExit-Guest.ps1"){& "$PSScriptRoot/ForestExit-Guest.ps1" -Action Install}
    return
}
if($Mode -ceq 'preforest'){
    if($Role -cne 'Host'){throw 'Host-only QA map transition'}
    & "$PSScriptRoot/ForestExit-Guest.ps1" -Action Travel
    return
}
trap{$_|Out-String|Set-Content "C:\HeroResults/personal-$Tag-$Role-$Mode-error.txt";exit 1}
if($Mode -ceq 'click' -and (Test-Path "$PSScriptRoot/enable-focused-mouse.txt")){& "$PSScriptRoot/Click-Observed92.ps1" -Role $Role; return}
if($Mode -cin 'click','save'){
    $d="C:\HeroDual\$Role"
    $p=@(Get-Process Wulin | Where-Object Path -ceq "$d\Wulin.exe")
    if($p.Count -ne 1 -or (Get-FileHash "$d/BepInEx/plugins/$bot").Hash -cne $hash){throw 'No pinned native bot'}
    $gamePid=$p[0].Id
    $txt=Get-Content "$d/BepInEx/LogOutput.log"
    if(!($txt -match "PERSONAL BOT READY pid=$gamePid")){throw 'Bot did not start'}
    $state=($txt|Select-String -Pattern "COLLECTIBLE QA state .* pid=$gamePid .*" |Select-Object -Last 1).Line
    if($state -notmatch 'map=(1301|1400) .*story=False control=True building=\d+ .*exact=True'){throw 'Target unavailable'}
    $map=$Matches[1]
    $verb=if($Mode -ceq 'click'){'search'}else{'save'}
    $request="$d/BepInEx/qa-personal-$gamePid.request"
    $pending="$request.$Tag.pending"
    [IO.File]::WriteAllText($pending,"$verb $map")
    [IO.File]::Move($pending,$request)
    $limit=[datetime]::UtcNow.AddSeconds(20)
    while(Test-Path $request){if([datetime]::UtcNow -gt $limit){throw 'Bot did not consume action'};Start-Sleep -Milliseconds 250}
    Start-Sleep -Seconds 3
    return
}
& "$PSScriptRoot/Recovery-Guest-Base.ps1" -Role $Role -Tag $Tag -Mode $Mode
if($Mode -ceq 'export'){
    $capture="C:\HeroResults\qa-$Tag-$Role"
    $gamePid=(Get-Content "$capture/build.json" -Raw|ConvertFrom-Json).PID
    $requests=@(Get-ChildItem "C:\HeroDual\$Role\BepInEx" -File -Filter "qa-personal-$gamePid.request.*.consumed"|ForEach-Object{
        [pscustomobject]@{File=$_.Name;Request=[IO.File]::ReadAllText($_.FullName);ModifiedUtc=$_.LastWriteTimeUtc.ToString('o')}
    })
    [pscustomobject]@{Role=$Role;PID=$gamePid;Requests=$requests}|ConvertTo-Json -Depth 3|Set-Content "$capture/personal-requests.json"
}


