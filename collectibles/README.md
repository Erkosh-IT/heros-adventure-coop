# Hero's Adventure Co-op 0.9.1 experimental collectibles

Two players can request an allowlisted world object's native hidden-item search. The Host selects one winner and records the reservation. The winner runs the game's original search. Its bag count and saved building flag must both agree before Host commits the result. The other player applies the game's building-only collected flag and checks that their own bag count stayed unchanged. [Release and test results](../build/collectibles-0.9.1-6bf44320/RESULTS.md)

| Native map / building SaveID | Object | Native search reward |
|---|---|---|
| 1301 / 11 | Dilapidated Temple stove at (2,2) | 2 Revival Pills, item 23204 |
| 1400 / 6 | Lost Forest bush at (34,5) | 1 Centipede, item 27103 |

Both entries use the same native mechanism. The catalog also pins the object name, cell and reward. A new entry needs independent evidence for its callback, conditions, ownership, story actions, item list and saved bit. A map and building ID alone are insufficient to authorize a reward. [Catalog](Catalog.cs) · [Native investigation and exclusions](research/README.md)

Both objects passed fresh-process native save/reload after ordinary manual saves. Two forced exits before saving lost the winner's pills. One occurred inside the native callback and one after both players observed Host's committed outcome. An older winner slot can remain uncollected even though the authority has committed it. [Native results and limitations](../build/collectibles-0.9.1-6bf44320/RESULTS.md)

## Runtime configuration

The defaults are `Network.Mode = Off` and `SharedPickup.Enabled = false`. In the offline dual-game Sandbox, each game has a distinct standard account, game directory, BepInEx root, and native save directory. For a paired campaign, configure both private copies of `BepInEx/config/local.herosadventure.coop.diagnostics.cfg` as follows. The peer uses `Mode = Join`. Generate one fresh 32-hex-digit token for a new pair, enter it on both sides, and retain it when reopening that campaign.

```ini
[Network]
Mode = Host
IPv4 = 127.0.0.1
Port = 32181
SessionToken = <same 32 hex digits on both sides>

[SharedPickup]
Enabled = true
```

Host/Join mode starts the character renderer. The offline marker's separate `RemoteVisual.Enabled` setting is unnecessary for these paired runs. Both processes must negotiate the same catalog before either can claim a shared object. The position protocol and remote character renderer are reused from the earlier build. [Plugin startup](DiagnosticPlugin.cs) · [Channel routing](net/PickupRouter.cs)

## Saves and recovery

Keep each player's native slots and their own `BepInEx/coop-pickup` directory together when restoring a paired campaign. The stove reuses the 0.9.0 receipt. Other objects have separate map- and building-specific receipts. The game writes its own bag and map flags through ordinary saves. Each multiplayer journal records intent and grant progress separately. A restart can reconcile an interrupted grant when the saved bit and expected item count agree. If delivery is ambiguous, a repeat reward is withheld. Deleting a receipt or changing the token creates a different recovery history. [Transaction code](SharedPickup.cs) · [Journal checks](PickupJournal.cs) · [0.9.0 receipt compatibility](journal-tests/results-567d709fcd/verdict.json)

## Rebuild and inspect

Run these commands from the repository root using the pinned test installation, generated IL2CPP wrappers and .NET SDK already present in this workspace.

```powershell
$mod = 'local/heros-adventure/mod'
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/collectibles/Build.ps1"
Get-FileHash -Algorithm SHA256 "$mod/collectibles/bin/HerosAdventureCoop.Diagnostics.dll"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/collectibles/journal-tests/Run.ps1"
```

Expected DLL SHA-256 is `6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350`. Build inputs and both older release hashes are recorded in the [build receipt](../build/collectibles-0.9.1-6bf44320/build.json). Sandbox-only helpers for observing native state, terminating a disposable process at the reward boundary, and perturbing local packets live in [qa](qa). The shipped DLL excludes those helpers.
