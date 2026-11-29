$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$old="$mod/build/thelastgame-dual-c4959f85f9"
$base=Get-Content "$old/control/recovery-lab.json" -Raw|ConvertFrom-Json
if((Get-FileHash "$old/Dual.wsb").Hash -cne $base.WSBSHA256 -or
   (Get-FileHash "$old/control/Guest.ps1").Hash -cne $base.GuestSHA256){throw 'Sandbox template changed'}
$dll='HerosAdventureCoop.Diagnostics.dll'
$compiled="$PSScriptRoot/../bin/$dll"
$pin=(Get-FileHash $compiled).Hash
if([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $compiled).Path).Version -ne [version]'0.9.3.0'){
    throw 'Build the 0.9.3 candidate first'
}
$r="$mod/build/thelastgame-dual-$([guid]::NewGuid().ToString('N').Substring(0,10))"
foreach($folder in 'control','release','commands','results'){[void][IO.Directory]::CreateDirectory("$r/$folder")}
$c="$r/control"
foreach($name in 'Guest','Player','UI','Character-Actions','Capture-WindowBurst','Observe-Loopback',
    'Inspect','Focus','Desktop','DismissPrompt','SlotFiles','Restore-TestSlot','Select-Seed','Arm-Test',
    'Recovery-Guest','Open-Checkpoint','Open-Checkpoint92','Click-Observed92','Save92-Guest','Save-Collectible',
    'Read-LiveGuest','Read-PartialDiskGuest','Forest-WalkGuest','Advance-Dialogue','Press-Game',
    'DesktopState','Navigate-Guest','CheckpointRelay','Control-CheckpointRelay','Deploy92-Guest'){
    Copy-Item -LiteralPath "$old/control/$name.ps1" -Destination $c
}
foreach($name in 'test-slots','forest','forest-ref','shrine-menu','menu-references'){
    Copy-Item -LiteralPath "$old/control/$name" -Destination $c -Recurse
}
foreach($name in 'pickup-observer-sha256.txt','pickup-target.txt','collectible-lab.json','files.json',
    'HerosAdventureCoop.QA.ShrineObserver.dll','HerosAdventureCoop.QA.CheckpointNavigator.dll'){
    Copy-Item -LiteralPath "$old/control/$name" -Destination $c
}
if((Get-FileHash "$c/files.json").Hash -cne '3B7C968FA34A95FB4B55162A22C15111BD311BEC372A0F04D4140B354FC2A9A3'){
    throw 'Game manifest changed'
}
$observer='HerosAdventureCoop.QA.CollectibleObserver.dll'
$observerPin='0DC501D2881A600532E3EAB65FAE3AF645C69CA84282B7E986336295DC01E894'
Copy-Item -LiteralPath "$old/control/candidate/$observer" -Destination $c
if((Get-FileHash "$c/$observer").Hash -cne $observerPin){throw 'Collectible observer changed'}
if((Get-FileHash "$c/HerosAdventureCoop.QA.CheckpointNavigator.dll").Hash -cne '516806CE5E37582C0AD0A6C41BD1A6E3E5F694D1B71E96968C037C2AA0644D0E'){
    throw 'Native load navigator changed'
}
Copy-Item -LiteralPath $compiled -Destination "$r/release/$dll"
if((Get-FileHash "$r/release/$dll").Hash -cne $pin){throw 'Candidate copy differs'}
$candidateStage=[IO.Directory]::CreateDirectory("$c/candidate92/$pin").FullName
Copy-Item -LiteralPath "$r/release/$dll" -Destination $candidateStage
@{Candidate=$pin;Directory=$true}|ConvertTo-Json|Set-Content "$c/candidate92.json" -Encoding UTF8
@{SHA256=$pin;ObserverSHA256=$observerPin;DebugDiamond=$false}|ConvertTo-Json|Set-Content "$c/character-release.json" -Encoding UTF8
$guest=[IO.File]::ReadAllText("$c/Guest.ps1")
$guest=$guest.Replace("'0.9.0.0'","'0.9.3.0'").Replace('0.9.0 pickup release','0.9.3 personal loot release').
    Replace('0.9.0 shared pickup','0.9.3 personal loot').Replace('HerosAdventureCoop.QA.ShrineObserver.dll',$observer)
$needle='$expectedObserver=(Get-Content ''C:\HeroSmoke\pickup-observer-sha256.txt'' -Raw).Trim()'
$guest=$guest.Replace($needle,('$expectedObserver='''+$observerPin+''''))
$guest=$guest.Replace("'[SharedPickup]','Enabled = true'","'[SharedPickup]','Enabled = false'")
$needle='    Start-Service seclogon'
$guest=$guest.Replace($needle,@'
    $deployed=foreach($side in $roles){
        & "C:\HeroSmoke\Navigate-Guest.ps1" -Action install -Role $side
        [pscustomobject]@{Role=$side;Candidate=$release.SHA256;Observer=$release.ObserverSHA256}
    }
    $deployed|ConvertTo-Json|Set-Content "$out/deployed-$($release.SHA256).json"
    & "C:\HeroSmoke\Recovery-Guest.ps1" -Role Host -Tag '000' -Mode deploy
    Start-Service seclogon
'@)
[IO.File]::WriteAllText("$c/Guest.ps1",$guest,[Text.UTF8Encoding]::new($true))
'1301'|Set-Content "$c/nav-map.txt"
'1'|Set-Content "$c/use-navigator.txt"
$bot='HerosAdventureCoop.QA.PersonalLootBot.dll'
$botPin='31DCF871151F50E939DC974D3050ED4146EB1BE68A49436ED75EC072622511E3'
if((Get-FileHash "$PSScriptRoot/personal-bot/bin/$bot").Hash -cne $botPin){throw 'Unknown personal-loot QA bot'}
Copy-Item -LiteralPath "$PSScriptRoot/personal-bot/bin/$bot" -Destination $c
$baseRunner=[IO.File]::ReadAllText("$c/Recovery-Guest.ps1").Replace('$deadline=[datetime]::UtcNow.AddSeconds(30)',
    '$deadline=[datetime]::UtcNow.AddSeconds(65)')
[IO.File]::WriteAllText("$c/Recovery-Guest-Base.ps1",$baseRunner)
Copy-Item -LiteralPath "$PSScriptRoot/Personal-Guest.ps1" -Destination "$c/Recovery-Guest.ps1" -Force
$wsb=[xml](Get-Content "$old/Dual.wsb" -Raw)
foreach($item in 'Networking','ClipboardRedirection','vGPU','AudioInput','VideoInput','PrinterRedirection'){
    if($wsb.Configuration.$item -cne 'Disable'){throw "Isolation differs: $item"}
}
if($wsb.Configuration.ProtectedClient -cne 'Enable'){throw 'Protected client required'}
$folders=@{'C:\HeroInput'=(Resolve-Path "$mod/../test-install").Path;'C:\HeroPlugin'="$r/release"
    'C:\HeroSmoke'=$c;'C:\HeroCommands'="$r/commands";'C:\HeroResults'="$r/results"}
foreach($map in $wsb.Configuration.MappedFolders.MappedFolder){
    $target=$map.SandboxFolder
    if(!$folders.ContainsKey($target) -or (($target -ceq 'C:\HeroResults') -ne ($map.ReadOnly -ceq 'false'))){
        throw 'Unexpected mapping in template'
    }
    $map.HostFolder=$folders[$target]
    $folders.Remove($target)
}
if($folders.Count){throw 'Incomplete mappings'}
$wsb.Save("$r/Dual.wsb")
@{Scope='TheLastGame GSE 0.9.3 disposable personal loot';Candidate=$pin
    GuestSHA256=(Get-FileHash "$c/Guest.ps1").Hash;WSBSHA256=(Get-FileHash "$r/Dual.wsb").Hash

}|ConvertTo-Json|Set-Content "$c/recovery-lab.json" -Encoding UTF8
$null=& "$PSScriptRoot/Stage-ForestApproach.ps1" -Run $r
$null=& "$PSScriptRoot/map-fixture/Stage-MapFixture.ps1" -Run $r
$r


