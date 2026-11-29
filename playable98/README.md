# Team stash 0.9.8

In a paired localhost test campaign, click **Stash** or press **Ctrl+I** during roaming. Select **Revival Pill**, choose the quantity and click **Deposit** or **Withdraw**. Each player sees their own native bag and the same Host-confirmed available and reserved counts.

Leave the game running while the status says it is waiting for Save0. When the panel asks the actor to restart, close that actor's game normally, relaunch it and load the saved slot. A committed transfer advances the authoritative revision and clears the reservation. Preserve both role journals and native saves if the panel reports a hold.

Enable `[PlayableStash] Enabled = true` in a newly staged campaign using the configured Host and Join roles with TeamStash enabled. Existing ledgers use their original format and campaign. The scoped Windows test deployment and offline Sandbox each use a separate campaign.

Run `powershell -NoProfile -ExecutionPolicy Bypass -File tools/qa.ps1 -Tier Fast` from the repository root. Integration uses the dedicated desktop accounts, prompts for credentials locally and requires the initial 2/0 test saves. For a subsequent independent run, stage a fresh campaign using `desktop/Stage-Desktop.ps1` with the installed pin as `-FromHash`. Release uses disposable offline Windows Sandbox. The destructive cut observer belongs exclusively to that guest.
