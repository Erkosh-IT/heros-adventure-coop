[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('HostFirst','JoinFirst','Simultaneous')][string]$Case,
    [Parameter(Mandatory)][string]$Checkpoint,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$UntouchedEvidenceTag,
    [Parameter(Mandatory)][string]$PluginFile,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$PluginSHA256,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ObserverSHA256,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$RaceSHA256
)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$build=(Resolve-Path "$mod/build").Path
$pin08='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$pin09='29480497C9D24FB26A088F89CC2B2BA67B491A52329B8D43287AA84B55D325A7'
$gamePin='BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174'
$gse='42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'
$filesPin='3B7C968FA34A95FB4B55162A22C15111BD311BEC372A0F04D4140B354FC2A9A3'
$old08="$build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll"
$old09="$build/interaction-0.9.0-29480497/HerosAdventureCoop.Diagnostics.dll"
$observerName='HerosAdventureCoop.QA.ShrineObserver.dll'
$observer=(Resolve-Path "$PSScriptRoot/observer/bin/$observerName").Path
$candidate=(Resolve-Path -LiteralPath $PluginFile).Path
$PluginSHA256=$PluginSHA256.ToUpperInvariant()
$ObserverSHA256=$ObserverSHA256.ToUpperInvariant()
function VerifyFile($path,$pin){
    $f=Get-Item -LiteralPath $path -Force
    if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-FileHash -LiteralPath $f.FullName).Hash -cne $pin){throw "File fingerprint mismatch: $path"}
}
function CheckRuntime($path){
    $expected=Get-Content "$build/thelastgame-dual-7dcf64e941/control/files.json" -Raw|ConvertFrom-Json
    $actual=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
    $byPath=@{};foreach($e in $expected){$byPath.Add($e.File,$e.SHA256)}
    if($expected.Count -ne 436 -or $actual.Count -ne $expected.Count -or
        $byPath['Wulin.exe'] -cne $gamePin -or $byPath['Wulin_Data\Plugins\x86_64\steam_api64.dll'] -cne $gse){throw 'Unexpected game identity or source file count'}
    foreach($e in $actual){
        if(!$byPath.ContainsKey($e.File) -or $e.SHA256 -cne $byPath[$e.File] -or
            $e.File -match '^BepInEx\\(patchers|plugins)\\'){throw "Unexpected game/runtime file: $($e.File)"}
        $byPath.Remove($e.File)
    }
    if($byPath.Count){throw 'Incomplete game manifest'}
}
function ReplaceOne([string]$text,[string]$from,[string]$to){
    if(([regex]::Matches($text,[regex]::Escape($from))).Count -ne 1){throw "Unexpected guest template: $from"}
    $text.Replace($from,$to)
}
VerifyFile $old08 $pin08
VerifyFile $old09 $pin09
VerifyFile "$build/thelastgame-dual-7dcf64e941/control/files.json" $filesPin
VerifyFile $candidate $PluginSHA256
VerifyFile $observer $ObserverSHA256
if($Case -eq 'Simultaneous'){
    if(!$RaceSHA256){throw 'Supply the separately compiled QA readiness observer pin for Simultaneous'}
    $RaceSHA256=$RaceSHA256.ToUpperInvariant()
    $raceName='HerosAdventureCoop.QA.ShrineRace.dll'
    $race=(Resolve-Path "$PSScriptRoot/race/bin/$raceName").Path
    VerifyFile $race $RaceSHA256
    $identity=[Reflection.AssemblyName]::GetAssemblyName($race)
    if($identity.Name -cne [IO.Path]::GetFileNameWithoutExtension($raceName) -or $identity.Version -ne [version]'0.9.0.0'){throw 'Wrong race helper'}
}elseif($RaceSHA256){throw 'Only Simultaneous may deploy the QA readiness observer'}
if($PluginSHA256 -in $pin08,$pin09){throw 'Supply the distinct pickup build, not an archived presentation or door DLL'}
foreach($pair in @(@($candidate,'HerosAdventureCoop.Diagnostics'),@($observer,[IO.Path]::GetFileNameWithoutExtension($observerName)))){
    $id=[Reflection.AssemblyName]::GetAssemblyName($pair[0])
    if($id.Name -cne $pair[1] -or $id.Version -ne [version]'0.9.0.0'){throw 'Unexpected pickup assembly identity'}
}

$slot=(Resolve-Path -LiteralPath $Checkpoint).Path
$results=Split-Path $slot
$source=Split-Path $results
if((Split-Path $slot -Leaf) -notmatch '^shrine-slot-(\d{3})$' -or
    (Split-Path $results -Leaf) -cne 'results' -or (Split-Path $source) -ne $build -or
    (Split-Path $source -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$'){throw 'Expected an exported single-game shrine QA checkpoint'}
$exportTag=(Split-Path $slot -Leaf).Substring('shrine-slot-'.Length)
foreach($dir in $source,$results,$slot,"$slot/Save0"){
    if((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link in checkpoint path'}
}
if(@(Get-ChildItem -LiteralPath $slot -Force -Recurse -Attributes ReparsePoint).Count){throw 'Unexpected checkpoint link'}
$single=Get-Content "$source/shrine-preflight.json" -Raw|ConvertFrom-Json
if($single.Role -cne 'Host' -or $single.Scope -cne 'single client observation of native hidden item' -or
    $single.BaselineSHA256 -cne $pin08 -or $single.Target -cne '1301,11,23204' -or $single.Files -ne 436){throw 'Expected single-game shrine staging receipt'}
CheckRuntime "$source/control/files.json"
$m=Get-Content "$slot/manifest.json" -Raw|ConvertFrom-Json
if($m.Scope -cne 'offline single-game TheLastGame QA manual Save0' -or $m.Profile -cne 'C:\Users\HeroHost' -or $m.Attempt -lt 1){throw 'Checkpoint export provenance mismatch'}
. "$mod/character/qa/SlotFiles.ps1"
$members=@(GetSlotMembers "$slot/Save0")
if($m.Members.Count -ne $members.Count){throw 'Checkpoint manifest member count mismatch'}
foreach($f in $members){
    $row=@($m.Members|Where-Object File -CEQ $f.Name)
    if($row.Count -ne 1 -or $row[0].Bytes -ne $f.Length){throw "Unexpected checkpoint member $($f.Name)"}
    VerifyFile $f.FullName $row[0].SHA256
}
$exportActions=@(Get-Content -LiteralPath "$source/commands/$exportTag.txt")
if('Host slot' -cnotin $exportActions -or (Get-Content "$results/$exportTag.status" -Raw).Trim() -cne 'OK' -or
    [int]$UntouchedEvidenceTag -le [int]$exportTag){throw 'Expected evidence from a post-export native reload'}
$processFiles=@(Get-ChildItem -LiteralPath $results -Filter "$UntouchedEvidenceTag-Host-process-*.json" -File)
if($processFiles.Count -ne 1){throw 'Expected one identified post-export game instance'}
$process=Get-Content -LiteralPath $processFiles[0].FullName -Raw|ConvertFrom-Json
if($process.Account -cne 'HeroHost' -or $process.Profile -cne $m.Profile -or $process.Attempt -le $m.Attempt -or
    [DateTimeOffset]::Parse($process.StartedUtc) -lt [DateTimeOffset]::Parse($m.Utc)){throw 'Evidence instance did not start after export'}
$log="$results/$UntouchedEvidenceTag-Host-LogOutput.log"
$native=@(& "$PSScriptRoot/Read-PickupEvidence.ps1" -LogFile $log|Where-Object Process -eq $process.PID)
if(!$native.Count -or @($native|Where-Object {$_.Event -ne 'state' -or $_.HiddenItemsPicked}).Count -or
    @($native|Select-Object -ExpandProperty Count -Unique).Count -ne 1){throw 'Expected native count and consistently untouched stove on the reloaded slot'}
$initialCount=$native[0].Count

# Start from the audited 0.8 dual environment without its forest save. Only the new run is changed.
$run=& "$mod/character/qa/Prepare.ps1" -PluginFile $old08 -PluginSHA256 $pin08
$run=(Resolve-Path -LiteralPath $run).Path
if((Split-Path $run) -ne $build -or (Split-Path $run -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$' -or $run -eq $source){throw 'Unexpected staging location'}
$control="$run/control"
$backup=(New-Item -ItemType Directory "$run/preparation-backup").FullName
Move-Item -LiteralPath "$run/Dual.wsb" -Destination "$backup/template.xml"
Copy-Item -LiteralPath "$control/Guest.ps1","$control/character-release.json","$run/release/HerosAdventureCoop.Diagnostics.dll" -Destination $backup
CheckRuntime "$control/files.json"
$wsb=[xml](Get-Content "$backup/template.xml" -Raw)
$cfg=$wsb.Configuration
foreach($opt in 'Networking','vGPU','AudioInput','VideoInput','PrinterRedirection','ClipboardRedirection'){
    if($cfg.SelectNodes($opt).Count -ne 1 -or $cfg.SelectSingleNode($opt).InnerText -cne 'Disable'){throw "Unexpected $opt"}
}
if($cfg.ProtectedClient -cne 'Enable' -or $cfg.MemoryInMB -ne 9216 -or
    $cfg.LogonCommand.Command -cne 'powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\HeroSmoke\Guest.ps1'){throw 'Unexpected Sandbox policy'}
$paths=@{'C:\HeroInput'=(Resolve-Path "$mod/../test-install").Path;'C:\HeroResults'="$run\results";'C:\HeroCommands'="$run\commands";
    'C:\HeroSmoke'="$run\control";'C:\HeroPlugin'="$run\release"}
foreach($mapping in $cfg.MappedFolders.MappedFolder){
    $key=[string]$mapping.SandboxFolder
    $access=if($key -ceq 'C:\HeroResults'){'false'}else{'true'}
    if(!$paths.ContainsKey($key) -or [IO.Path]::GetFullPath($mapping.HostFolder) -ne $paths[$key] -or $mapping.ReadOnly -cne $access){throw "Unexpected Sandbox mapping $key"}
    $paths.Remove($key)
}
if($paths.Count -or @(Get-ChildItem "$run/results","$run/commands" -Force).Count){throw 'Incomplete mappings or reused run'}
$seed=(New-Item -ItemType Directory "$control/test-slots").FullName
$seedRows=foreach($role in 'Host','Join'){
    $dest=[IO.Directory]::CreateDirectory("$seed/$role/Save0").FullName
    foreach($f in $members){
        $row=$m.Members|Where-Object File -CEQ $f.Name
        Copy-Item -LiteralPath $f.FullName -Destination $dest
        VerifyFile "$dest/$($f.Name)" $row.SHA256
        [pscustomobject]@{Role=$role;File=$f.Name;Bytes=$f.Length;SHA256=$row.SHA256}
    }
}
@{Schema=1;Scope='guest-generated TheLastGame QA Save0';SteamDLL=$gse;Utc=$m.Utc;Members=$seedRows} |
    ConvertTo-Json -Depth 4|Set-Content "$seed/manifest.json" -Encoding UTF8
Copy-Item -LiteralPath $observer -Destination "$control/$observerName"
VerifyFile "$control/$observerName" $ObserverSHA256
$ObserverSHA256|Set-Content "$control/pickup-observer-sha256.txt" -Encoding Ascii
'1301,11,23204'|Set-Content "$control/pickup-target.txt" -Encoding Ascii
$guest=[IO.File]::ReadAllText("$control/Guest.ps1")
$guest=ReplaceOne $guest "[version]'0.8.0.0'" "[version]'0.9.0.0'"
$guest=ReplaceOne $guest 'Wrong 0.8.0 release' 'Wrong 0.9.0 pickup release'
$guest=ReplaceOne $guest "files plus 0.8.0 SHA256=" "files plus 0.9.0 shared pickup SHA256="
$guest=ReplaceOne $guest "'[RemoteCharacter]'" "'[SharedPickup]','Enabled = true','[SharedInteraction]','Enabled = false','[RemoteCharacter]'"
$install=@'
        $obs='HerosAdventureCoop.QA.ShrineObserver.dll'
        $expectedObserver=(Get-Content 'C:\HeroSmoke\pickup-observer-sha256.txt' -Raw).Trim()
        if($release.ObserverSHA256 -cne $expectedObserver){throw 'Observer pin mismatch'}
        Copy-Item -LiteralPath "C:\HeroSmoke\$obs" -Destination "$d\BepInEx\plugins\$obs"
        if((Get-FileHash -LiteralPath "$d\BepInEx\plugins\$obs").Hash -cne $expectedObserver -or
            @(Get-ChildItem -LiteralPath "$d\BepInEx\plugins" -Recurse -File).Count -ne 2){throw 'Unexpected guest plugins'}
'@
$anchor='        $diamond=([bool]$release.DebugDiamond).ToString().ToLowerInvariant()'
$guest=ReplaceOne $guest $anchor ($install+[environment]::NewLine+$anchor)
if($Case -eq 'Simultaneous'){
    Copy-Item -LiteralPath $race -Destination "$control/$raceName"
    VerifyFile "$control/$raceName" $RaceSHA256
    $RaceSHA256|Set-Content "$control/pickup-race-sha256.txt" -Encoding Ascii
    $hostOnly=@'
        if($role -ceq 'Host'){
            $raceName='HerosAdventureCoop.QA.ShrineRace.dll'
            $racePin=(Get-Content 'C:\HeroSmoke\pickup-race-sha256.txt' -Raw).Trim()
            if($release.Case -cne 'Simultaneous' -or $release.RaceSHA256 -cne $racePin -or
                (Get-FileHash -LiteralPath "C:\HeroSmoke\$raceName").Hash -cne $racePin){throw 'Race helper pin mismatch'}
            Copy-Item -LiteralPath "C:\HeroSmoke\$raceName" -Destination "$d\BepInEx\plugins\$raceName"
            if((Get-FileHash -LiteralPath "$d\BepInEx\plugins\$raceName").Hash -cne $racePin -or
                @(Get-ChildItem -LiteralPath "$d\BepInEx\plugins" -File -Recurse).Count -ne 3){throw 'Unexpected Simultaneous host plugin set'}
        }
'@
    $guest=ReplaceOne $guest $anchor ($hostOnly+[environment]::NewLine+$anchor)
}
$relayPin=$null
if($Case -eq 'JoinFirst'){
    $relay="$PSScriptRoot/Relay-PickupLoss.ps1"
    $relayPin=(Get-FileHash -LiteralPath $relay).Hash
    Copy-Item -LiteralPath $relay -Destination $control
    VerifyFile "$control/Relay-PickupLoss.ps1" $relayPin
    $guest=ReplaceOne $guest "'Port = 32181'" '"Port = $rolePort"'
    $guest=ReplaceOne $guest $anchor ('        $rolePort=if($role -eq ''Join''){32182}else{32181}'+[Environment]::NewLine+$anchor)
    $start=@'
    if((Get-FileHash -LiteralPath 'C:\HeroSmoke\Relay-PickupLoss.ps1').Hash -cne $release.RelaySHA256){throw 'Wrong relay fingerprint'}
    $relayProc=Start-Process "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Relay-PickupLoss.ps1' -WindowStyle Hidden -PassThru
    $limit=(Get-Date).AddSeconds(30)
    while(!(Test-Path 'C:\HeroDual\pickup-relay-ready')){
        if($relayProc.HasExited -or (Get-Date) -ge $limit){throw 'JoinFirst relay did not start'}
        Start-Sleep -Milliseconds 100
    }
    Note "JoinFirst loss relay pid=$($relayProc.Id) 127.0.0.1:32182 -> 127.0.0.1:32181"
'@
    $guest=ReplaceOne $guest '    Start-Service seclogon' ($start+[Environment]::NewLine+'    Start-Service seclogon')
    $closeRelay=@'
    if($relayProc){
        [IO.File]::WriteAllText('C:\HeroDual\stop-pickup-relay','stop')
        if(!$relayProc.WaitForExit(7000)){Note 'JoinFirst relay did not flush before shutdown'}
    }
'@
    $anchor='    foreach($r in $roles){try{Evidence $r ''final''}catch{}}'
    $guest=ReplaceOne $guest $anchor ($closeRelay+[Environment]::NewLine+$anchor)
}
$tok=$null;$errors=$null
[void][Management.Automation.Language.Parser]::ParseInput($guest,[ref]$tok,[ref]$errors)
if($errors.Count){throw $errors[0]}
[IO.File]::WriteAllText("$control/Guest.ps1",$guest,[Text.UTF8Encoding]::new($true))
Copy-Item -LiteralPath $candidate -Destination "$run/release/HerosAdventureCoop.Diagnostics.dll" -Force
VerifyFile "$run/release/HerosAdventureCoop.Diagnostics.dll" $PluginSHA256
@{Version='0.9.0.0';Case=$Case;SHA256=$PluginSHA256;ObserverSHA256=$ObserverSHA256;DebugDiamond=$false;RelaySHA256=$relayPin;RaceSHA256=$RaceSHA256} |
    ConvertTo-Json|Set-Content "$control/character-release.json" -Encoding UTF8
[ordered]@{Status='PREPARED_ONLY';Version='0.9.0.0';Case=$Case;PluginSHA256=$PluginSHA256;ObserverSHA256=$ObserverSHA256;
    Reference08SHA256=$pin08;Reference09SHA256=$pin09;GameSHA256=$gamePin;GseSHA256=$gse;Files=436;
    SourceCheckpoint=$slot;SourceManifestSHA256=(Get-FileHash "$slot/manifest.json").Hash;VerifiedMembersPerRole=$members.Count;
    ObservedMap=1301;Building=11;Item=23204;UntouchedNativeCount=$initialCount;ReloadEvidenceSHA256=(Get-FileHash $log).Hash;
    InitialSetSHA256=(Get-FileHash "$seed/manifest.json").Hash;GuestScriptSHA256=(Get-FileHash "$control/Guest.ps1").Hash;
    Loopback='127.0.0.1:32181';RelaySHA256=$relayPin;RaceSHA256=$RaceSHA256;JoinPort=$(if($relayPin){32182}else{32181});SharedPickup=$true;SharedDoor=$false}|
    ConvertTo-Json|Set-Content "$run/pickup-dual-preflight.json" -Encoding UTF8
$wsb.Save("$run/Dual.wsb")
$run
