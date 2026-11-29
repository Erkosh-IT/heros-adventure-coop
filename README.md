# Hero's Adventure: Road to Passion — Co-op Mod (`v42`)

Real-time two-player cooperative multiplayer mod for **Hero's Adventure: Road to Passion** (*Unity 2020.3.13f1 IL2CPP / BepInEx 6 IL2CPP*), supporting **LAN**, **Radmin VPN (`26.0.0.0/8`)**, **Tailscale (`100.64.0.0/10`)**, and single-PC local loopback (`127.0.0.1`).

---

## Features (`desktop-scope-v42`)

- **Real-Time Smooth Roaming & World Map Sync (`DiamondLink` + `RoamingSmoothFollower`)**:
  - Continuous 3-state locomotion sync (`Idle / Walk / Run`) across all standard roaming maps (wild areas, villages, cities, dungeons).
  - Live partner head-icon gliding smoothly across the **World Map (`BigMap`)** and live partner pin on the local map / minimap (`M`).
  - Automatic orphan/clone cleanup across map transitions and teleports.
- **Tactical Co-op Turn-Based Combat (`BattleRuntime` + `MirrorBattleController` + `NativeDefenceGate`)**:
  - Strict **same-map battle join gate**: partner can observe (`,`) and volunteer (`V`) into battles when both players are on the same standard roaming map.
  - Full guest combat controls in Mirror Battle: tile movement, **native direct-click Normal Attack (`40000`)**, learned skills/martial arts, defence, rest (`F11`), and synchronized combat rewards.
  - Turn-ticket watchdog preventing stalled turns on large / high-move-range maps.
- **Shared Co-op Stash (`LiveStash` — `Ctrl + I`)**:
  - Real-time authenticated item deposits and withdrawals for consumables, crafting materials, recipes, martial arts manuals, and unequipped standard gear.
  - **Stage 4 Fail-Closed World Protection**: quest items, story props, keys, and plot bosses remain strictly isolated so neither player can corrupt the other's campaign progression.
- **Authenticated LAN / VPN Transport (`CoopNetworkPolicy`)**:
  - Fail-closed IPv4 validation (`127.0.0.0/8`, RFC1918 LAN, Tailscale `100.64.0.0/10`, Radmin VPN `26.0.0.0/8` — public internet IPs rejected).
  - HMAC-SHA256 packet authentication across all 6 UDP channels (`basePort` through `basePort + 7`, default `32181–32188`).
  - Host listens on all channels; Join dials outbound only (zero inbound firewall rules needed on Join).

---

## Pre-Built Plugin Binaries (`release/`)

Ready-to-use `desktop-scope-v42` BepInEx 6 IL2CPP plugins are located in [`release/desktop-scope-v42/`](release/desktop-scope-v42/):

| File | Version | SHA-256 |
|---|---|---|
| `HerosAdventureCoop.Diagnostics.dll` | `0.10.0` | `287BAC35D2B12F525290E9CDD47A4FE6C5EF55C692C03312DEDDE2BED122591B` |
| `HerosAdventureCoop.BattlePilot.dll` | `0.10.7` | `DD82A55E49A28FD64357DF7FF79A07E37B1F76C237CF55B3277AECF2EDFAF86D` |
| `HerosAdventureCoop.GameUi.dll` | `0.1.0` | `BD8F50E015602DD10A0656E54783DF2580CC30C80855E1132631D4ED8B88F10C` |
| `HerosAdventureCoop.Views.dll` | `0.1.0` | `F934A8E4191749F098A97DA3BB6A45A69021C584D1BC8439CFBFDBEFDFA49994` |

Optional standalone developer testing menu (`F8`): [`release/dev-tools/HerosAdventure.DevTools.dll`](release/dev-tools/HerosAdventure.DevTools.dll) (`F319A2541E61D970A861BF6C96441B0BC4C957B4142A82A1E1D92027D222F3B3`).

---

## Two-PC Setup (Radmin VPN / Tailscale / LAN)

1. Install **BepInEx 6 Unity IL2CPP (x64)** into both players' game folders (matching game build `v2026.07.13`).
2. Copy the four `HerosAdventureCoop.*.dll` files from `release/desktop-scope-v42/` into `<GameFolder>\BepInEx\plugins\`.
3. Copy `release/desktop-scope-v42/HerosAdventureCoop.network.sample.json` to `<GameFolder>\BepInEx\config\HerosAdventureCoop.network.json` on both PCs:
   - **Host PC**:
     ```json
     {
       "allowNonLoopback": true,
       "bindAddress": "0.0.0.0",
       "hostAddress": "127.0.0.1",
       "sharedSecret": "replace-with-your-own-16-plus-char-secret",
       "basePort": 32181
     }
     ```
     *(Allow inbound UDP `32181-32188` in Windows Firewall using `release/desktop-scope-v42/Open-Host-Firewall-Ports.bat`.)*
   - **Join PC**:
     ```json
     {
       "allowNonLoopback": true,
       "bindAddress": "0.0.0.0",
       "hostAddress": "<HOST_RADMIN_OR_TAILSCALE_OR_LAN_IP>",
       "sharedSecret": "replace-with-your-own-16-plus-char-secret",
       "basePort": 32181
     }
     ```
4. In `<GameFolder>\BepInEx\config\local.herosadventure.coop.diagnostics.cfg`:
   - Set `Mode = Host` on Host (`CreateIfMissing = true`) and `Mode = Join` on Join (`CreateIfMissing = false`).
   - Set `Battle.Enabled = true`, `TeamStash.Enabled = true`, `PlayableStash.Enabled = true`, and use the same GUID for `TeamStash.CampaignId` on both PCs.
5. In `<GameFolder>\BepInEx\config\local.herosadventure.coop.battlepilot.cfg`:
   - Set `Pilot.Enabled = true` and `Pilot.MirrorBattle = true`.

---

## In-Game Controls

| Action | Default Key |
|---|---|
| Observe partner's active battle (same map) | `,` (`Comma`) |
| Volunteer / join partner's battle | `V` |
| Normal Attack in Mirror Battle | Direct click on adjacent/in-range enemy |
| Rest in battle | `F11` (or UI button) |
| Open / close Shared Co-op Stash | `Ctrl + I` |

---

## Game-Free Unit Tests

All unit test suites run standalone without launching the game or requiring game assets:

```powershell
dotnet run --project battle104/tests/SkillTests.csproj
dotnet run --project ui-overhaul/tests/PresentationTests.csproj
dotnet run --project playable98/authority/tests/RepeatTests.csproj
dotnet run --project battle100/tests/RuntimeTests.csproj
dotnet run --project withdrawal/tests/WithdrawalWireTests.csproj
```

---

## Repository Structure

- `net/` — `DiamondLink` real-time UDP position/locomotion sync & `UdpWire` framing
- `withdrawal/` — `CoopNetworkPolicy` (LAN/VPN validation + HMAC derivation) & `WithdrawalWire` reliable state channel
- `character/` — `RemoteVisual` & `NativeRemote` sprite/animation avatar rendering and cleanup
- `battle100/` — Core `DiagnosticPlugin`, `BattleRuntime`, `LiveStash`, `RemoteMapMarker`, `RoamingSmoothFollower`
- `battle101/`..`battle104/` — `TrainingBattlePilot`, `MirrorBattleController`, `MirrorBattleState`, `MirrorRewardSync`, `NativeDefenceGate`, `DefenceChannel`
- `ui-overhaul/` — `GameUiPlugin`, `Views`, `JoinActionBar`, `StashWindow`
- `dev-tools/` — Optional standalone `HerosAdventure.DevTools` plugin (`F8`)
- `release/desktop-scope-v42/` — Verified `v42` plugin DLLs, sample network config, and firewall helper
