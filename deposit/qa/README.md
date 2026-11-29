# TheLastGame/GSE deposit qualification

The two Wulin processes run in separate standard-user profiles inside the same offline Windows Sandbox. The game and loader input, QA controller, candidate DLL and command folder are mapped read-only. Only the fresh evidence directory is writable. Staging does not start any process or change Windows settings.

```powershell
$m = 'local/heros-adventure/mod'
$qa = "$m/deposit/qa"
$archive = '<exact candidate release directory>'
$pin = (Get-Content "$archive/build.json" -Raw | ConvertFrom-Json).SHA256
$run = powershell -NoProfile -ExecutionPolicy Bypass -File "$qa/Prepare-DepositLab.ps1" -Candidate "$archive/HerosAdventureCoop.Diagnostics.dll" -ExpectedSHA256 $pin
```

After reviewing the new lab's `Dual.wsb` and confirming the physical-host startup record still matches `physical-boot.json`, launch that WSB. Run the controller only against this live guest.

```powershell
Start-Process -FilePath "$env:windir/System32/WindowsSandbox.exe" -ArgumentList $run/Dual.wsb
powershell -NoProfile -ExecutionPolicy Bypass -File "$qa/Drive-Deposit.ps1" -Run $run
powershell -NoProfile -ExecutionPolicy Bypass -File "$qa/Verify-DepositEvidence.ps1" -Run $run -ExpectedSHA256 $pin
powershell -NoProfile -ExecutionPolicy Bypass -File "$qa/cut/Stage-CutCases.ps1" -Run $run
powershell -NoProfile -ExecutionPolicy Bypass -File "$qa/cut/Drive-CutCases.ps1" -Run $run
```

Each stage needs its own success status and readbacks. A controller timeout or closed window alone does not establish a game defect. The positive drive collects native bag counts, files for each native manual slot, each role's build/PID, the Host ledger, gameplay screenshots and control logs. The guest-only QA helper dispatches the same main-thread Host request as the production Ctrl+Alt+Insert shortcut while the game reports controllable roaming, waits for save evidence, restarts Host and verifies that the stash changes only after a successful fresh load. Check the visible label on both original screenshots. There are no remote deposit commands in this Host-only pilot.

The separate interruption trial uses a fresh campaign and a pinned guest-only test helper. It stops just the disposable Host process at the boundary between native removal and saving. The original positive ledger remains intact. The script then tests personal loot and movement on a fresh forest seed before closing both roles and shutting down the guest. If a physical-host restart interrupts a run, preserve its evidence and stop.
