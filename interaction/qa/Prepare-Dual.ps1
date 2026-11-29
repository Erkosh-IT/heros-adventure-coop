[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$PluginSHA256,
    [string]$Checkpoint,
    [ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ObserverSHA256,
    [ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$FixtureSHA256
)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$reference="$mod/build/thelastgame-dual-7dcf64e941"
$baseline="$mod/build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll"
$candidate="$mod/interaction/bin/HerosAdventureCoop.Diagnostics.dll"
$baselinePin='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$manifestPin='3B7C968FA34A95FB4B55162A22C15111BD311BEC372A0F04D4140B354FC2A9A3'
$PluginSHA256=$PluginSHA256.ToUpperInvariant()
function Pin([string]$Path,[string]$Hash){
    if((Get-Item -LiteralPath $Path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint -or
        (Get-FileHash -LiteralPath $Path).Hash -cne $Hash){throw "Fingerprint mismatch: $Path"}
}
function ReplaceOnce([string]$Body,[string]$Old,[string]$New){
    if([regex]::Matches($Body,[regex]::Escape($Old)).Count -ne 1){throw "Expected exactly one guest template match: $Old"}
    $Body.Replace($Old,$New)
}
Pin $baseline $baselinePin
Pin "$reference/control/files.json" $manifestPin
Pin $candidate $PluginSHA256
$name=[Reflection.AssemblyName]::GetAssemblyName($candidate)
if($name.Name -cne 'HerosAdventureCoop.Diagnostics' -or $name.Version -ne [version]'0.9.0.0'){throw 'Unexpected candidate identity'}
if(!$Checkpoint){$Checkpoint="$mod/build/thelastgame-dual-b3bb6f185a/results/qa-saves-forest"}

# This creates a new, fully checked run (never reuses or launches an existing game).
$run=& "$mod/character/qa/Prepare.ps1" -PluginFile $baseline -PluginSHA256 $baselinePin -Checkpoint $Checkpoint
$run=(Resolve-Path -LiteralPath $run).Path
if((Split-Path $run) -ne (Resolve-Path "$mod/build").Path -or
    (Split-Path $run -Leaf) -notmatch '^thelastgame-dual-[a-f0-9]{10}$' -or $run -eq $reference){throw 'Unexpected new run location'}
$backup=(New-Item -ItemType Directory "$run/preparation-backup").FullName
Move-Item -LiteralPath "$run/Dual.wsb" -Destination "$backup/Dual.wsb.xml"
foreach($relative in 'control/Guest.ps1','control/character-release.json','release/HerosAdventureCoop.Diagnostics.dll'){
    Copy-Item -LiteralPath "$run/$relative" -Destination $backup
}
Pin "$backup/HerosAdventureCoop.Diagnostics.dll" $baselinePin
$control="$run/control"
Copy-Item -LiteralPath "$PSScriptRoot/Observe-ForgeWire.ps1" -Destination $control
foreach($tool in 'Verify-ForgePixels.ps1','ForgePixels.cs','Export-ForgeReceipt.ps1'){
    Copy-Item -LiteralPath "$PSScriptRoot/$tool" -Destination $control
}

# Compare all current runtime paths and hashes, irrespective of directory listing order.
$expected=Get-Content "$reference/control/files.json" -Raw|ConvertFrom-Json
$current=Get-Content "$control/files.json" -Raw|ConvertFrom-Json
if($expected.Count -ne $current.Count){throw 'Runtime file count changed'}
$expectedPaths=@{};foreach($f in $expected){$expectedPaths.Add($f.File,$f.SHA256)}
foreach($f in $current){
    if(!$expectedPaths.ContainsKey($f.File) -or $expectedPaths[$f.File] -cne $f.SHA256){throw "Unexpected runtime member $($f.File)"}
    $expectedPaths.Remove($f.File)
}
if($expectedPaths.Count){throw 'Omitted runtime member'}
$xml=[xml](Get-Content -LiteralPath "$backup/Dual.wsb.xml" -Raw)
$c=$xml.Configuration
foreach($item in 'Networking','vGPU','ClipboardRedirection','AudioInput','VideoInput','PrinterRedirection'){
    if($c.SelectNodes($item).Count -ne 1 -or $c.SelectSingleNode($item).InnerText -cne 'Disable'){throw "Unexpected $item"}
}
if($c.ProtectedClient -cne 'Enable' -or $c.MemoryInMB -ne '9216' -or
    $c.LogonCommand.Command -cne 'powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\HeroSmoke\Guest.ps1'){throw 'Unexpected guest policy or entrypoint'}
$map=@{'C:\HeroInput'=(Resolve-Path "$mod/../test-install").Path;'C:\HeroPlugin'="$run\release";
    'C:\HeroSmoke'="$run\control";'C:\HeroCommands'="$run\commands";'C:\HeroResults'="$run\results"}
$entries=@($c.MappedFolders.MappedFolder)
if($entries.Count -ne $map.Count){throw 'Unexpected mapping count'}
foreach($entry in $entries){
    $key=[string]$entry.SandboxFolder
    $access=if($key -ceq 'C:\HeroResults'){'false'}else{'true'}
    if(!$map.ContainsKey($key) -or $entry.ReadOnly -cne $access -or
        [IO.Path]::GetFullPath($entry.HostFolder) -ne $map[$key] -or
        ((Get-Item -LiteralPath $entry.HostFolder).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Unexpected mapping $key"}
    $map.Remove($key)
}
if($map.Count -or @(Get-ChildItem "$run/results","$run/commands" -Force).Count){throw 'Expected fresh offline run'}

$guest=[IO.File]::ReadAllText("$control/Guest.ps1")
$guest=ReplaceOnce $guest "[version]'0.8.0.0'" "[version]'0.9.0.0'"
$guest=ReplaceOnce $guest 'Wrong 0.8.0 release' 'Wrong 0.9.0 release'
$guest=ReplaceOnce $guest 'files plus 0.8.0 SHA256=' 'files plus 0.9.0 SharedInteraction=True SHA256='
$guest=ReplaceOnce $guest "'[RemoteCharacter]'" "'[SharedInteraction]','Enabled = true','[RemoteCharacter]'"
foreach($helper in @(
    @{Dir='observer';Name='HerosAdventureCoop.QA.ForgeObserver.dll';Install='Install-Observer.ps1';Pin=$ObserverSHA256}
    @{Dir='fixture';Name='HerosAdventureCoop.QA.ForgeTravel.dll';Install='Install-Fixture.ps1';Pin=$FixtureSHA256}
)){
    if(!$helper.Pin){continue}
    $pinValue=$helper.Pin.ToUpperInvariant()
    $source="$PSScriptRoot/$($helper.Dir)/bin/$($helper.Name)"
    Pin $source $pinValue
    $helperDir=(New-Item -ItemType Directory "$control/$($helper.Dir)").FullName
    Copy-Item -LiteralPath $source -Destination $helperDir
    Pin "$helperDir/$($helper.Name)" $pinValue
    Copy-Item -LiteralPath "$PSScriptRoot/$($helper.Dir)/$($helper.Install)" -Destination $control
    $pinValue|Set-Content "$control/$($helper.Dir)-sha256.txt" -Encoding ASCII
    $line='        $diamond=([bool]$release.DebugDiamond).ToString().ToLowerInvariant()'
    $guest=ReplaceOnce $guest $line ('        & C:\HeroSmoke\'+$helper.Install+' -Role $role'+[Environment]::NewLine+$line)
}
$tokens=$null;$errors=$null
[void][Management.Automation.Language.Parser]::ParseInput($guest,[ref]$tokens,[ref]$errors)
if($errors.Count){throw "Generated guest harness failed syntax validation: $($errors[0])"}
[IO.File]::WriteAllText("$control/Guest.ps1",$guest,[Text.UTF8Encoding]::new($true))
$release="$run/release/HerosAdventureCoop.Diagnostics.dll"
Copy-Item -LiteralPath $candidate -Destination $release -Force
Pin $release $PluginSHA256
if(@(Get-ChildItem "$run/release" -Force).Count -ne 1){throw 'Unexpected production release file'}
@{Version=$name.Version.ToString();SHA256=$PluginSHA256;DebugDiamond=$false;SharedInteraction=$true} |
    ConvertTo-Json | Set-Content "$control/character-release.json" -Encoding UTF8
Pin $baseline $baselinePin
[ordered]@{Version=$name.Version.ToString();PluginSHA256=$PluginSHA256;BaselineSHA256=$baselinePin;
    ReferenceManifestSHA256=$manifestPin;VerifiedRuntimeFiles=$current.Count;Checkpoint=(Resolve-Path -LiteralPath $Checkpoint).Path;
    CheckpointManifestSHA256=(Get-FileHash "$control/test-slots/manifest.json").Hash;
    GuestSHA256=(Get-FileHash "$control/Guest.ps1").Hash;Loopback='127.0.0.1:32181';SharedInteraction=$true;
    ObserverSHA256=$ObserverSHA256;FixtureSHA256=$FixtureSHA256;Status='PREPARED_ONLY'}|ConvertTo-Json|Set-Content "$run/interaction-preflight.json" -Encoding UTF8
Copy-Item -LiteralPath "$backup/Dual.wsb.xml" -Destination "$run/Dual.wsb"
$run
