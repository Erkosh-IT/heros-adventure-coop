param()
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$baseline="$mod/build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll"
$pin='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$observerPin='66DBC999F5E5485C1EF6D9DA3037B577B58687F70EF51A5F2CC52A88E6F47765'
$observer="$PSScriptRoot/observer/bin/HerosAdventureCoop.QA.ShrineObserver.dll"
if((Get-FileHash -LiteralPath $observer).Hash -cne $observerPin){throw 'Wrong read-only observer build'}
$checkpoint="$mod/build/thelastgame-dual-b3bb6f185a/results/qa-saves-forest"
$run=& "$mod/character/qa/Prepare.ps1" -PluginFile $baseline -PluginSHA256 $pin -Checkpoint $checkpoint
$run=(Resolve-Path -LiteralPath $run).Path
$control="$run/control"
$manifest=Get-Content "$control/files.json" -Raw|ConvertFrom-Json
if($manifest.Count -ne 436 -or @( $manifest | Where-Object File -match '^BepInEx\\(patchers|plugins)\\').Count){throw 'Unexpected staged game runtime contents'}
$expected=Get-Content "$mod/build/thelastgame-dual-a54ce3e058/control/files.json" -Raw|ConvertFrom-Json
$hashes=@{};foreach($e in $expected){$hashes.Add($e.File,$e.SHA256)}
foreach($e in $manifest){if($e.SHA256 -cne $hashes[$e.File]){throw "Runtime fingerprint mismatch $($e.File)"};$hashes.Remove($e.File)}
if($hashes.Count){throw 'Missing game/runtime member'}
$backup=(New-Item -ItemType Directory "$run/preparation-backup").FullName
Move-Item -LiteralPath "$run/Dual.wsb" -Destination "$backup/unused-dual.xml"
Copy-Item "$control/Guest.ps1" "$backup/Guest.ps1"
$xml=[xml](Get-Content "$backup/unused-dual.xml" -Raw)
$c=$xml.Configuration
foreach($f in 'Networking','ClipboardRedirection','AudioInput','VideoInput','vGPU','PrinterRedirection'){
    if($c.SelectSingleNode($f).InnerText -cne 'Disable'){throw "Unexpected Sandbox feature $f"}
}
if($c.ProtectedClient -cne 'Enable'){throw 'Unexpected ProtectedClient setting'}
$extra=@($c.MappedFolders.MappedFolder|Where-Object SandboxFolder -ceq 'C:\HeroPlugin')
if($extra.Count -ne 1){throw 'Unexpected plugin mapping'}
[void]$c.MappedFolders.RemoveChild($extra[0])
$paths=@{'C:\HeroInput'=(Resolve-Path "$mod/../test-install").Path;'C:\HeroResults'="$run\results";'C:\HeroCommands'="$run\commands";'C:\HeroSmoke'="$run\control"}
foreach($m in $c.MappedFolders.MappedFolder){
    $key=[string]$m.SandboxFolder
    $access=if($key -ceq 'C:\HeroResults'){'false'}else{'true'}
    if(!$paths.ContainsKey($key) -or $paths[$key] -ne [IO.Path]::GetFullPath($m.HostFolder) -or $m.ReadOnly -cne $access){throw "Unexpected mapping $key"}
    $paths.Remove($key)
}
if($paths.Count){throw 'Missing mapping'}
function ReplaceOne($text,$a,$b){
    if(([regex]::Matches($text,[regex]::Escape($a))).Count -ne 1){throw "Template mismatch: $a"}
    $text.Replace($a,$b)
}
$guest=[IO.File]::ReadAllText("$control/Guest.ps1")
$guest=ReplaceOne $guest '$roles=''Host'',''Join'';' '$roles=@(''Host'');'
$first=$guest.IndexOf('        $plugin="$d\BepInEx\plugins')
$last=$guest.IndexOf([Environment]::NewLine+'    }',$first)
if($last -lt 0){$last=$guest.IndexOf("`n    }",$first)}
if($first -lt 0 -or $last -le $first){throw 'Missing guest plugin section'}
$install=@'
        $waitUntil=(Get-Date).AddMinutes(20)
        while(!(Test-Path 'C:\HeroSmoke\pickup-observer-sha256.txt')){
            if((Get-Date) -gt $waitUntil){throw 'Read-only observer was not staged before timeout'}
            Start-Sleep -Seconds 1
        }
        $dll='HerosAdventureCoop.QA.ShrineObserver.dll'
        $observerPin=(Get-Content 'C:\HeroSmoke\pickup-observer-sha256.txt' -Raw).Trim()
        $targetPin=(Get-Content 'C:\HeroSmoke\pickup-target.txt' -Raw).Trim()
        if($observerPin -notmatch '^[0-9A-F]{64}$' -or $targetPin -cne '1301,11,23204'){throw 'Unexpected observation target or observer pin'}
        $dest=Join-Path "$d\BepInEx\plugins" $dll
        Copy-Item -LiteralPath "C:\HeroSmoke\$dll" -Destination $dest
        if((Get-FileHash $dest).Hash -ne $observerPin -or [Reflection.AssemblyName]::GetAssemblyName($dest).Name -cne ([IO.Path]::GetFileNameWithoutExtension($dll))){throw 'Observer fingerprint mismatch'}
        if(@(Get-ChildItem "$d\BepInEx\plugins" -Recurse -File).Count -ne 1){throw 'Unexpected additional plugin'}
        Note "$role verified $($manifest.Count) files; observer=$observerPin; target=$targetPin; standard account=$user"
'@
$guest=$guest.Remove($first,$last-$first).Insert($first,$install)
$guest=ReplaceOne $guest "'info' {Evidence" ("'slot' {& 'C:\HeroSmoke\Export-ShrineSlot.ps1' -Tag `$id}"+[Environment]::NewLine+"                    'info' {Evidence")
$err=$null;$tok=$null
[void][Management.Automation.Language.Parser]::ParseInput($guest,[ref]$tok,[ref]$err)
if($err.Count){throw $err[0]}
[IO.File]::WriteAllText("$control/Guest.ps1",$guest,[Text.UTF8Encoding]::new($true))
Copy-Item -LiteralPath "$PSScriptRoot/Export-ShrineSlot.ps1" -Destination $control
Copy-Item -LiteralPath "$PSScriptRoot/Verify-Single.ps1" -Destination $control
Copy-Item -LiteralPath $observer -Destination $control
$observerPin | Set-Content "$control/pickup-observer-sha256.txt" -Encoding Ascii
'1301,11,23204' | Set-Content "$control/pickup-target.txt" -Encoding Ascii
$xml.Save("$run/Shrine.wsb")
[pscustomobject]@{Role='Host';Scope='single client observation of native hidden item';Files=$manifest.Count;BaselineSHA256=$pin;ObserverSHA256=$observerPin;CheckpointSHA256=(Get-FileHash "$control/test-slots/manifest.json").Hash;Target='1301,11,23204'} |
    ConvertTo-Json|Set-Content "$run/shrine-preflight.json" -Encoding UTF8
$run
