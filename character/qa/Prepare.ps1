[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$PluginSHA256,
    [string]$PluginFile = (Join-Path (Split-Path $PSScriptRoot) 'bin/HerosAdventureCoop.Diagnostics.dll'),
    [switch]$DebugDiamond,
    [string]$Checkpoint
)
$ErrorActionPreference='Stop'
$mod=Split-Path (Split-Path $PSScriptRoot)
$plugin=(Get-Item -LiteralPath $PluginFile -Force).FullName
if((Get-Item -LiteralPath $plugin).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected release link'}
if((Get-FileHash -LiteralPath $plugin).Hash -ne $PluginSHA256){throw 'Release SHA-256 mismatch'}
$assembly=[Reflection.AssemblyName]::GetAssemblyName($plugin)
if($assembly.Name -ne 'HerosAdventureCoop.Diagnostics' -or $assembly.Version -ne [version]'0.8.0.0'){throw 'Expected the 0.8.0.0 diagnostics assembly'}

# This only prepares a new run. Reuse its complete TheLastGame/loader and
# archived 0.7.0 fingerprint checks, guest accounts, and offline WSB template.
$run=& "$mod/dual/Prepare.ps1"
$run=(Resolve-Path -LiteralPath $run).Path
$config=Join-Path $run 'Dual.wsb'
$xml=[xml](Get-Content -LiteralPath $config -Raw)
$cfg=$xml.Configuration
if($cfg.Networking -ne 'Disable' -or $cfg.ClipboardRedirection -ne 'Disable' -or $cfg.ProtectedClient -ne 'Enable' -or $cfg.vGPU -ne 'Disable'){throw 'Unexpected Sandbox policy'}
$release=New-Item -ItemType Directory "$run/release"
Copy-Item -LiteralPath $plugin -Destination "$release/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash "$release/HerosAdventureCoop.Diagnostics.dll").Hash -ne $PluginSHA256){throw 'Staged release hash mismatch'}
$m=@($cfg.MappedFolders.MappedFolder|Where-Object SandboxFolder -eq 'C:\HeroPlugin')
if($m.Count -ne 1 -or $m[0].ReadOnly -ne 'true'){throw 'Expected one read-only release mapping'}
$m[0].HostFolder=$release.FullName
foreach($script in 'Guest','Player','Character-Actions','Capture-WindowBurst','Restore-TestSlot','SlotFiles','Checkpoint-Slots','Seed-TestSlot','Press-Game','Decline-GuestPrompt','Replace-StoppedRelease','Enable-JoinDiamond'){
    Copy-Item -LiteralPath "$PSScriptRoot/$script.ps1" -Destination "$run/control" -Force
}
. "$PSScriptRoot/Character-Actions.ps1"
ExportMenuReferences "$mod/build/thelastgame-dual-dd55a43595/results" "$run/control/menu-references"
@{Version=$assembly.Version.ToString();SHA256=$PluginSHA256.ToUpperInvariant();DebugDiamond=[bool]$DebugDiamond} | ConvertTo-Json | Set-Content "$run/control/character-release.json" -Encoding UTF8
if($Checkpoint){& "$PSScriptRoot/Stage-Checkpoint.ps1" -Checkpoint $Checkpoint -ControlDirectory "$run/control"}
$xml.Save($config)
$run
