# Training battle companion

This experimental BepInEx plugin runs in the isolated dual-game lab. Both games need the pinned core DLL, the same pilot DLL, localhost Host/Join settings, and separate HeroHost/HeroJoin profiles. The companion reuses the core's pairing token and binds the action channel at the movement port plus five. It refuses an incompatible core or a QA driver capable of starting a competing controller.

With both game processes closed, place the companion beside the core in each test game's BepInEx plugins directory. Set `[Battle] Enabled = true` in the core configuration and `[Pilot] Enabled = true` in `BepInEx/config/local.herosadventure.coop.battlepilot.cfg`. The pilot defaults to disabled.

1. On Host, reach the ordinary shopkeeper in map 20310. Press **F7** to request the stock friendly duel.
2. On Join, press **F9** to observe the invitation. Once a native state arrives, press **F10** to volunteer the supported starter loadout.
3. On Host's native manual turn, press **F7** again to accept the authenticated volunteer. A native mismatch holds the trial before input is enabled.
4. Play Host's own native turn normally. When the separate temporary ally gets a voluntary manual action offer, press **F11** on Join to request one stock Rest. Only native action and scheduler evidence confirms the request.

The Host and Join trial keys can be rebound in the pilot's `[Controls]` section. F9/F10 belong to the core. The trial handles one duel and one guest request per process. To roll back, close both disposable game processes, disable the pilot and remove the pilot DLL from the two test copies. Runtime unload is refused while a bound actor remains in battle.

For automation, `HerosAdventureCoop.TrainingBattlePilot` exposes the same main-thread actions through `StartDuel`, `Observe`, `Volunteer`, `Materialize`, and `RequestRest`. `Evidence`, `TestHostInputs`, and `AfterTrial` capture the state and ownership checks. The standalone plugin has no dependency on QA request files.
