# Hero's Adventure Co-op 0.9.3 personal loot

The two game processes own separate native profiles. Each local game's stock HiddenItem interaction handles eligibility, its reward, presentation, inventory and saved flag. The personal-loot plugin installs the 0.8.0 remote-character presentation and transports committed map positions. Its assembly contains no shared pickup controller, reward callback, replica mark or checkpoint writer. A stale `[SharedPickup] Enabled = true` entry has no effect in this assembly. The two researched test objects are the Dilapidated Temple stove and the Lost Forest bush. [Plugin entry point](DiagnosticPlugin.cs) Â· [Build inputs](Build.ps1) Â· [Native interaction research](../pickup/research/native.md)

Use a fresh TheLastGame/GSE game copy and a separate disposable profile for each role. The network startup checks the local BepInEx tree for exclusive-campaign data. Finding a nonempty legacy journal directory stops co-op startup and identifies the directory in the log. A copied native save can already contain a collected flag even if its original plugin directory is missing. The game stores that flag without recording whether a peer set it. Start a fresh campaign for this mode. [Legacy profile check](DiagnosticPlugin.cs)

Both roles use the same personal-loot DLL, private session token and UDP port. In the offline Sandbox use loopback, with `Network.Mode` set to `Host` and `Join` respectively. The two roles save and load separately. Keep the build hash with each runtime result because an earlier experimental recovery binary also used version 0.9.3.

```powershell
$m = 'local/heros-adventure/mod'
powershell -NoProfile -ExecutionPolicy Bypass -File "$m/personal-loot/Build.ps1"
Get-FileHash "$m/personal-loot/bin/HerosAdventureCoop.Diagnostics.dll"
```

Two builds produced SHA-256 `D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E`. The archive has the compiled plugin, source inputs, pins and movement transport fixture output. [Build manifest](../build/personal-loot-0.9.3-d26f4d9b/build.json) Â· [Movement fixture](../build/personal-loot-0.9.3-d26f4d9b/movement-fixture.log)

The compiled startup-method verifier checked all five legacy directory names, the nonempty-directory predicate, and the refusal branch returning before construction of the movement link. It also checked the absence of the exclusive config binding, pickup controller, native grant, mark and OpenChest action references. This result covers managed IL control flow. Refusal with an actual legacy profile in a running game remains unverified. The source archive, compiled candidate and verifier output identify the exact tested bytes. [Compiled DLL](../build/personal-loot-0.9.3-d26f4d9b/HerosAdventureCoop.Diagnostics.dll) · [Source archive](../build/personal-loot-0.9.3-d26f4d9b/source-0.9.3.zip) · [Startup verification](../build/personal-loot-0.9.3-d26f4d9b/startup-il.log) · [Verifier](qa/Test-StartupIL.ps1)
