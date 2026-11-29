# Co-op 0.9.0 candidate for TheLastGame/GSE

**The first shared interaction remains unverified.** The real Host read the forge as open and its passage cell as blocked. Native dialogue began at the village entrance. The test stopped before either player requested a door change. The shipped base-block tilemap independently marks the same passage as blocked. The two-client 0.8.0 release remains the presentation baseline. [Host observation](../build/thelastgame-dual-a54ce3e058/results/019-Host-LogOutput.log) · [Authored block grid](research/forge-block-cells.txt) · [Dialogue screenshot](../build/thelastgame-dual-a54ce3e058/results/020-Host.png) · [Independent visual verdict](../build/thelastgame-dual-a54ce3e058/results/forge-pixels.json)

The production plugin has one optional shared interaction. With `[SharedInteraction] Enabled = true` on **both** peers, press **G** within two grid steps of the outside forge door on map 1100. Both players must be roaming on that map. Pressing G requests the opposite of the observed state. The Host checks the initiating actor's range. Closing requires an empty passage. Reopening applies only to a closure made by this feature on the same native instance. A normal stock free-open action on that closure also requests Host approval. The gate to enter the forge is a separate object. [Native target and events](research/maps.md) · [Adapter](ForgeDoor.cs) · [Input and lifecycle](SharedForge.cs)

The folder builds against the fingerprinted game and reuses 0.8.0 character rendering and frame data. Network mode and shared interaction both default to off. An older peer can exchange positions with 0.9.0. Writes require both peers to negotiate the same target. The guest repeats an absolute request until the Host replies. Both peers verify the native result before the Host can accept another change. The session uses the existing shared-token UDP protocol. [Protocol and failure handling](net/PROTOCOL.md) · [Native research and design](DESIGN.md)

## Rebuild and reproduce inside isolation

Run the following preparation commands at the repository root. Build compilation, fingerprints and staging operate on the workspace. The test programs run inside the generated offline Windows Sandbox.

```powershell
$mod = 'local/heros-adventure/mod'
$pin = '29480497C9D24FB26A088F89CC2B2BA67B491A52329B8D43287AA84B55D325A7'
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/interaction/Build.ps1"
if ((Get-FileHash "$mod/interaction/bin/HerosAdventureCoop.Diagnostics.dll").Hash -ne $pin) { throw 'Candidate hash mismatch' }
dotnet build "$mod/interaction/network-tests/DoorTests.csproj" --configfile "$mod/mock/NuGet.Config"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/interaction/qa/Prepare-Regressions.ps1" -IncludeDoor -CandidateSHA256 $pin
```

Open the generated `Regression.wsb` when the preceding Sandbox has fully closed. Read its `results/status.txt`, `DoorTests.log` and `CompiledCandidate.log`. The visual regression uses original 0.8.0 PNGs and has separate output for each receiver. [Regression script](qa/Run-Regressions.ps1)

For the real two-game run, use `qa/Prepare-Dual.ps1` with the candidate SHA and separately pinned QA helpers. By default it uses the isolated `qa-saves-forest` checkpoint. Its sibling `qa-saves` is the opening clearing. The harness checks 436 runtime files against the baseline manifest, makes two guest-local installs and creates two standard accounts with separate save directories. The only writable host mapping is the run's results folder. Use the generated `Dual.wsb` to launch the games. [Preparation](qa/Prepare-Dual.ps1)

The following pins reproduce this run from the repository root, after building the production release.

~~~powershell
$mod = 'local/heros-adventure/mod'
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/interaction/qa/observer/Build.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/interaction/qa/fixture/Build.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/interaction/qa/Prepare-Dual.ps1" -PluginSHA256 29480497C9D24FB26A088F89CC2B2BA67B491A52329B8D43287AA84B55D325A7 -ObserverSHA256 436F3244F3C14DBA24BEB3D315F4644B6AAB50FDFA6DC8C2E1910E9A9C30B74A -FixtureSHA256 C7DF0CCDD2A96121EADAE69D510AF1CA3F7F180944858D177A99A620E583AEA8
~~~

Open the printed run's Dual.wsb only after the previous sandbox has shut down. Keep the packaged scene helper and observer separate from the production release. The historical route reproduces a dialogue and a blocked passage. [Recorded runtime result](../build/thelastgame-dual-a54ce3e058/RESULTS.md)

## Scope and next steps

1. Exclude the forge as a walking-barrier proof. Screen the other objects for a clear base tile or a different reversible gameplay effect and an ordinary, accessible checkpoint. Establish whether the chosen interaction can complete in each direction on this build. Require matching object identity, art, save-backed bit, native walkability and screenshots from both processes. Record ordinary campaign access separately from fixture setup.
2. Exercise loss of ownership, leaving the map while closed and reconnecting from a fresh peer at the validated site. Check the original passage state on return and in a reloaded disposable save.
3. Extend the object allowlist only after another object's native conditions, event dispatch, collision and persistence are understood. Keep revisioned snapshots separate from one-time rewards or quest decisions.

The current movement protocol carries committed grid position. Peer appearance identity and turning in place remain unsynchronized. Combat, multiplayer quests and shared campaign saves need separate authority and recovery rules.
