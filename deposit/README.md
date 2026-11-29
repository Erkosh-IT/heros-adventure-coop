# 0.9.5 Host deposit pilot

The candidate supports one deposit of one ordinary Revival Pill (template 23204) per new test campaign. Both roles use the same candidate DLL. The stash uses the existing read-only snapshot protocol. Only an explicit local Host action can start a deposit. Guest packets contain no mutation command.

## Test procedure

Run the game exclusively in the offline two-role Sandbox. The staging script derives a fresh lab from the audited 0.9.4 configuration, verifies the game and plugin pins, assigns isolated profiles and configures guest loopback. It enables `[HostDeposit] Enabled=true` on Host. The default is false. Each role also requires its network mode, pairing secret and campaign ID. Both older stash formats and native saves remain separate from the pilot ledger. [Lab preparation](qa/Prepare-DepositLab.ps1)

1. In the Host game, obtain two native Revival Pills, save to the test manual Save0 and reload it. Join keeps its own character, bag and save slot. Both stash displays must show empty at revision 1.
2. During controllable roaming with Join connected, focus Host and press **Left Ctrl + Left Alt + Insert** once. The pilot checks the native bag, persists an intent, calls `PlayerTeamManager.RemoveItem(23204, 1, false)` and reads the bag again. The predicted post-removal fingerprint includes capacity, currency, shortcut assignments and ordered bag rows. Modified bag rows and ineligible pill stacks block the pilot. Removing one from a stack of two requires no free inventory slot.
3. Wait for **DEPOSIT SAVED** in the Host log. The adapter initiates the stock manual save and waits for the native save coroutine, native error checks, and a complete descendant Save0 generation. The shared stash still has zero pills. Avoid a second save or a different load while this receipt is pending.
4. Close Host normally. Reopen Host and load that same Save0. Its native bag must match the saved post-removal fingerprint. An atomic Host ledger update credits one pill at revision 2 and records the terminal receipt. Join receives the updated snapshot. A subsequent Host restart requires a matching native load before the committed balance is advertised.

The staging, keypress and drive scripts are QA tooling. The coordinator must compare the actual native readbacks, receipt and saved files when evaluating a run. A button press, HUD label or successful script exit alone cannot verify a transfer. [Native adapter](NativeDeposit.cs) · [Ledger phases and interruption rules](LEDGER.md) · [Native method research](../team-stash/TRANSFERS.md)

## Scope

The pilot uses a fresh Host-owned campaign and the TheLastGame/GSE manual test slot. It supports the original trusted pair over loopback. Join deposits, second deposits, withdrawals and migration are outside its acceptance criteria. A crash can leave a pill pending and unavailable. The pilot preserves the original receipt for diagnosis and refuses automatic compensation. Backups of the ledger and native saves have independent rollback boundaries.

## Reproduction

From the repository root, these commands build the production candidate and run standalone tests. The test programs use fresh synthetic storage under the project directory.

```powershell
$m = 'local/heros-adventure/mod'
powershell -NoProfile -ExecutionPolicy Bypass -File "$m/deposit/Build.ps1"
Get-FileHash "$m/deposit/bin/HerosAdventureCoop.Diagnostics.dll" -Algorithm SHA256
powershell -NoProfile -ExecutionPolicy Bypass -File "$m/deposit/qa/Test-OfflineDeposit.ps1"
```

For a withdrawal pilot, first qualify native bag capacity, partial-stack merging and the checked add path on disposable saves. Reserve one available stash pill before authorizing one native addition. Require a successful native readback, stock save and fresh-process reload before consuming that reservation. Once native dispatch is possible, a timeout cannot safely release it. [Native add, capacity and reservation design](../team-stash/TRANSFERS.md)
