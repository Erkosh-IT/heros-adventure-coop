# Team stash 0.9.4

This candidate adds an optional, read-only stash for a pair of TheLastGame/GSE saves. The Host owns one ledger. Join displays its authenticated snapshot while connected and discards the visible balance when the Host disappears. Personal pickups, bags and native saves continue to belong to their respective players.

## Campaign configuration

Use a fresh, offline dual-game Sandbox lab. Pair two specific native test profiles by assigning them one random campaign GUID and one private 32-hex session token. Keep both stable across restarts. This pairing is explicit. The game supplies no verified immutable campaign identifier in this experiment. Reusing both values for unrelated saves in the same Host profile would select the same stash.

Set `Network.Mode` to `Host` or `Join`, `Network.IPv4` to `127.0.0.1`, `Network.Port` to `32181` and `Network.SessionToken` to the shared secret in each lab copy. `RemoteVisual.Enabled` is unnecessary in network mode. The stash is off by default. In both role configurations set:

```ini
[TeamStash]
Enabled = true
CampaignId = <shared GUID with hyphens>
Port = 32182
CreateIfMissing = false
ShowDisplay = true
```

Set `CreateIfMissing = true` on the Host only for initial enrollment. Once the Host has created the ledger, close the Host and set it back to false. The automated replay lab routes Join through a guest-local relay on 32183 to Host port 32182. Keep the Host ledger, ownership file, profile and pairing information together across restarts. Join cannot recover funds, replace the Host or choose a new authority. This version exposes no balance-changing operation. Its real-game production balance starts at zero and stays there.

## Rebuild and validate

The tested trust boundary is two cooperating processes on offline guest loopback. The inherited movement protocol sends its session token in its packet payload. Someone who can capture movement traffic can derive the stash authentication key for that campaign. Use a separate, independently provisioned stash secret before extending the design to untrusted networks. [Movement packets](../net/DiamondLink.cs) · [Stash wire format](PROTOCOL.md)

Run from the repository root with the pinned dependencies and the existing local QA fixtures:

```powershell
$m = 'local/heros-adventure/mod'
powershell -NoProfile -ExecutionPolicy Bypass -File "$m/team-stash/Build.ps1"
Get-FileHash "$m/team-stash/bin/HerosAdventureCoop.Diagnostics.dll"
powershell -NoProfile -ExecutionPolicy Bypass -File "$m/network-tests/run.ps1"
```

The release directory contains the compiled DLL, source archive, compiler input hashes, and test report. The source archive includes the prior movement transport and character-rendering sources used in this exact build. Stash checks use synthetic nonempty rows only in standalone fixtures. The two-client lab exercises production empty-state synchronization, independent native pickups and save/reload. [Ledger format](LEDGER.md) · [Staging script](qa/Prepare-StashLab.ps1) · [Runtime cases](qa/Run-StashCases.ps1)
