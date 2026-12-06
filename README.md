# Hero's Adventure Co-op 1.0.0

## How to install

1. Download **HerosAdventureCoop-1.0.0.zip** from [Releases](https://github.com/Erkosh-IT/heros-adventure-coop/releases). This is an experimental Windows x64 mod for the tested game build **2026.07.13**; other builds are unverified.
2. Back up your saves. Install **BepInEx 6 IL2CPP x64, build 6.0.0-be.793**, in the game folder next to `Wulin.exe`. The mod download does not include BepInEx or the game.
3. With the game closed, copy the archive's `BepInEx` folder into your game folder. When updating, replace all four mod DLLs together; keep your existing configuration and saves.
4. Start the game once, then close it to generate configuration files. Both players must use the same game build and mod release.
5. In `BepInEx/config/local.herosadventure.coop.battlepilot.cfg`, set:
   ```ini
   [Pilot]
   Enabled = true
   MirrorBattle = true
   ```

## For Host

1. Connect both computers to the same LAN, Radmin VPN, or Tailscale network.
2. Create `BepInEx/config/HerosAdventureCoop.network.json`:
   ```json
   {
     "allowNonLoopback": true,
     "bindAddress": "0.0.0.0",
     "hostAddress": "127.0.0.1",
     "sharedSecret": "REPLACE_WITH_A_PRIVATE_SECRET_AT_LEAST_16_CHARACTERS",
     "basePort": 32181
   }
   ```
3. Generate two identifiers in PowerShell: `[guid]::NewGuid().ToString('N')` for the session token, then `[guid]::NewGuid().ToString('D')` for the campaign ID. Keep these values for this campaign and share them privately with Join, along with your secret and LAN/VPN IPv4.
4. Edit these sections in `BepInEx/config/local.herosadventure.coop.diagnostics.cfg`:
   ```ini
   [Network]
   Mode = Host
   IPv4 = 127.0.0.1
   Port = 32181
   SessionToken = YOUR_32_HEX_SESSION_TOKEN

   [Battle]
   Enabled = true

   [TeamStash]
   Enabled = true
   CampaignId = YOUR_CAMPAIGN_GUID
   CreateIfMissing = true

   [PlayableStash]
   Enabled = true
   ```
5. Allow inbound **UDP 32181–32188** in Windows Firewall for this game's `Wulin.exe`, restricted to your friend's LAN/VPN IPv4. Run the game normally, without administrator privileges, and load your own save.

Use **Ctrl+I** for the shared stash while roaming. For supported cooperative encounters, stay on the same map; **F7** is the default Host accept key. These bindings can be changed in the plugin configuration.

## For Join

1. Follow **How to install** and connect to the Host's LAN/VPN.
2. Create the same `HerosAdventureCoop.network.json`, using the Host's private secret and port. Set `hostAddress` to the **Host's LAN/VPN IPv4** instead of `127.0.0.1`.
3. Use the Host's diagnostics configuration above, changing `Mode = Join` and `CreateIfMissing = false`. Copy the exact same `SessionToken` and `CampaignId`.
4. Launch the game normally and load your own save. Go to the same map as Host. Press **comma (,)** to observe an eligible battle, then **V** to volunteer. **F11** rests during your turn; **Ctrl+I** opens the stash while roaming.

Each player keeps their own character and save. Stash visibility yields to battles and native dialogues. Encounter support is limited; this release does not promise complete quest or world synchronization.