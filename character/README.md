# Co-op 0.8.0 · remote roaming character

Target build: TheLastGame / GSE, with the pinned Wulin.exe, GameAssembly.dll and Unity 2020.3.13f1c1. Use the existing BepInEx 6.0.0-be.793 IL2CPP staging tree. [Native presentation evidence](PRESENTATION.md)

## Build and stage

The [recorded two-client run](../build/thelastgame-dual-7dcf64e941/RESULTS.md) includes both full-resolution windows and the independent movement, facing, map and reconnect checks.

From the repository root in Windows PowerShell:

~~~powershell
Set-ExecutionPolicy -Scope Process RemoteSigned -Force
$character = (Resolve-Path 'local/heros-adventure/mod/character').Path
& "$character/Build.ps1"
& "$character/Check-Interop.ps1"
$plugin = Join-Path $character 'bin/HerosAdventureCoop.Diagnostics.dll'
$hash = '6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
if ((Get-FileHash -LiteralPath $plugin -Algorithm SHA256).Hash -ne $hash) { throw 'Build differs from the Sandbox-tested release.' }
$run = & "$character/qa/Prepare.ps1" -PluginFile $plugin -PluginSHA256 $hash
Get-Content "$run/Dual.wsb"
~~~

The [archived DLL](../build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll) can also be passed as `-PluginFile` with the same pin. The preparer creates a fresh evidence directory. The offline Sandbox copies the verified game, loader and plugin into separate guest-local Host and Join trees, each owned by a separate standard Windows account. The plugin occupies the same BepInEx plugin slot as 0.7.0. Each guest-local install should contain a single HerosAdventureCoop.Diagnostics.dll in BepInEx/plugins. The pinned 0.7.0 binary, source and older QA harness remain available. Closing the disposable guest retires its game copies and saves.

## Configuration

Both players use BepInEx/config/local.herosadventure.coop.diagnostics.cfg inside their respective game trees. The harness sets the roles and creates the shared 32-hex-digit session token inside the guest. The Host binds to 127.0.0.1:32181; Join connects to that address.

~~~ini
[Network]
Mode = Host
IPv4 = 127.0.0.1
Port = 32181
SessionToken = <same private 32 hexadecimal digits on both sides>

[RemoteCharacter]
DebugDiamond = false
Diagnostics = false
~~~

Choose Join on the second client. Mode defaults to Off. Both Host and Join enable the character automatically. DebugDiamond overlays the committed peer cell for positional diagnosis. Diagnostics enables sample logging and bounded capture in the QA environment. The harness enables diagnostics for its test runs. Keep HERO_COOP_VISUAL_SMOKE unset during networked runs; it selects the older offline-only smoke path.

Launch the WSB through Windows Sandbox. The physical host runs only the staging and evidence tools.

~~~powershell
Start-Process "$env:windir/System32/WindowsSandbox.exe" -ArgumentList ('"'+$run+'\Dual.wsb"')
~~~

For a fresh repeat of the recorded forest test, pass the test's guest-generated checkpoint when preparing the run. Once both titles have loaded, open the manual Lost Forest slot separately in each window. Each game already has its own network role. The following commands export both windows and request normal shutdown when finished.

~~~powershell
$checkpoint = (Resolve-Path 'local/heros-adventure/mod/build/thelastgame-dual-b3bb6f185a/results/qa-saves').Path
$run = & "$character/qa/Prepare.ps1" -PluginFile $plugin -PluginSHA256 $hash -Checkpoint $checkpoint
Start-Process "$env:windir/System32/WindowsSandbox.exe" -ArgumentList ('"'+$run+'\Dual.wsb"')
# After loading the manual slots, move just one native player at a time.
& "$character/qa/Send-Action.ps1" -Run $run -Actions @('Host shot','Host info','Join shot','Join info')
# When finished with the disposable session
& "$character/qa/Send-Action.ps1" -Run $run -Actions @('Host end')
~~~

V2 packets carry committed grid positions. The receiving client uses native visual assets from its own roaming model. The last movement determines heading; cosmetic identity and a facing change while standing still have no wire representation in this protocol. Remote visuals have no gameplay authority. Shared battles, quests, NPC interactions, inventory and campaign saves are outside this milestone.
