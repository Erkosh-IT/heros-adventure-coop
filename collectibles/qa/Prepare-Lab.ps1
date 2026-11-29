param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$runDir=(Resolve-Path $Run).Path
if((Split-Path $runDir) -cne (Resolve-Path "$mod/build").Path -or (Split-Path $runDir -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$' -or
    @(Get-ChildItem "$runDir/results","$runDir/commands" -Force).Count){throw 'Fresh staged run required'}
$c="$runDir/control"
$previous='2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'
$pre=Get-Content "$runDir/pickup-dual-preflight.json" -Raw|ConvertFrom-Json
if($pre.PluginSHA256 -cne $previous -or $pre.Case -cne 'HostFirst' -or $pre.Files -ne 436 -or $pre.UntouchedNativeCount -ne 0){throw 'Expected untouched 0.9.0 shrine baseline'}
$xml=[xml](Get-Content "$runDir/Dual.wsb" -Raw)
foreach($s in 'Networking','ClipboardRedirection','vGPU','AudioInput','VideoInput','PrinterRedirection'){
    if($xml.Configuration.SelectSingleNode($s).InnerText -cne 'Disable'){throw "Isolation policy mismatch $s"}
}
if($xml.Configuration.ProtectedClient -cne 'Enable' -or @($xml.Configuration.MappedFolders.MappedFolder).Count -ne 5){throw 'Unexpected guest configuration'}
foreach($mapping in $xml.Configuration.MappedFolders.MappedFolder){
    if(($mapping.SandboxFolder -ceq 'C:\HeroResults') -ne ($mapping.ReadOnly -ceq 'false')){throw 'Unexpected guest write mapping'}
}
& "$mod/pickup/qa/Stage-ShrineMenus.ps1" -Run $runDir
$forest="$mod/build/thelastgame-dual-7dcf64e941/control/test-slots"
Copy-Item -LiteralPath $forest -Destination "$c/forest" -Recurse
$manifest=Get-Content "$c/forest/manifest.json" -Raw|ConvertFrom-Json
if($manifest.Members.Count -ne 32 -or $manifest.SteamDLL -cne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'){throw 'Unexpected forest checkpoint'}
foreach($entry in $manifest.Members){
    if($entry.Role -notin 'Host','Join' -or $entry.File -notmatch '^\w+\.save$' -or (Get-FileHash "$c/forest/$($entry.Role)/Save0/$($entry.File)").Hash -cne $entry.SHA256){throw 'Unknown forest member'}
}
$file="$c/Guest.ps1"
$source=[IO.File]::ReadAllText($file)
if((Get-FileHash $file).Hash -cne $pre.GuestScriptSHA256){throw 'Unexpected initial guest runner'}
$from="                    'info' {Evidence "+'$role $id}'
$new=@'
                    'menus' {
                        & "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File 'C:\HeroSmoke\Open-Checkpoint.ps1' -Role $role
                        if($LASTEXITCODE){throw "Could not verify native $role checkpoint navigation"}
                    }
                    'save91' {& 'C:\HeroSmoke\Save-Collectible.ps1' -Role $role}
                    'deploy91' {& 'C:\HeroSmoke\Deploy-Collectible.ps1'}
                    'seed91' {& 'C:\HeroSmoke\Select-Seed.ps1' -Seed $part[2] -Tag $id -Campaign $part[3]}
                    'receipt' {& 'C:\HeroSmoke\Export-Receipts.ps1' -Role $role -Tag $id}
                    'arm91' {& 'C:\HeroSmoke\Arm-Test.ps1' -Role $role -Tag $id -Mode $part[2]}
                    'trace91' {& 'C:\HeroSmoke\Trace-Test.ps1' -Mode $part[2]}
'@
if(!$source.Contains($from)){throw 'Missing command anchor'}
Copy-Item $file "$runDir/preparation-backup/guest-before-091.ps1"
$source=$source.Replace($from,$new+[Environment]::NewLine+$from).Replace('AddMinutes(50)','AddMinutes(180)')
$err=$null;$null=[Management.Automation.Language.Parser]::ParseInput($source,[ref]$null,[ref]$err)
if($err.Count){throw $err[0]}
[IO.File]::WriteAllText($file,$source,[Text.UTF8Encoding]::new($true))
@{Scope='0.9.1 isolated collectibles';Baseline=$previous;Files=436;ForestManifest=(Get-FileHash "$c/forest/manifest.json").Hash;
  GuestSHA256=(Get-FileHash $file).Hash;WSBSHA256=(Get-FileHash "$runDir/Dual.wsb").Hash}|ConvertTo-Json|Set-Content "$c/collectible-lab.json"
$runDir
