# Withdrawal interruption tests

Use the running disposable TheLastGame/GSE dual-client lab after the verified 0.9.5 deposit, 0.9.6 migration, and first independently verified withdrawal. The controller checks the physical boot record. External networking and clipboard redirection must both be disabled in the lab configuration.

```powershell
$q = 'local/heros-adventure/mod/withdrawal/qa/cases'
$run = '<existing dual-client lab directory>'
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/Build.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/../title/Build.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/Stage-Cases.ps1" -Run $run
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/Drive-Cases.ps1" -Run $run -End
```

Each experiment starts from guest-local copies of the sixteen native Save0 files per role and the funded, authenticated Host ledger. Restoration requires both games to have stopped. Each trial archives the previous state and verifies the restored bytes against the captured deposit. The guest observer can terminate only its own pinned game process following a matching role, campaign, PID and expiring stage instruction.

| Case | Observed boundary |
|---|---|
| S | Both roles make another ordinary manual save after the completed transfer. Both fresh processes must load the saved bags and show the terminal stash balance. |
| A | Host has received the request and has yet to reserve a pill. |
| B, F | Host has persisted the reservation and has yet to publish permission. |
| C, G | Join has recorded the native inventory increase immediately before the manual save. |
| D, G | Join has recorded the complete manual save immediately before publishing proof. |
| E | Host has written the terminal receipt immediately before acknowledging it. |
| Mid | During a genuine Join save, a guest-local watcher looks for different generations among the native save members. The verifier requires independent post-exit hashes confirming a mixed slot. |
| H | Two guest-local UDP relays forward the real games’ movement and withdrawal traffic. The withdrawal relay drops one request, one permit and one final reply, duplicates a request, then replays the original session's request and permit after Join restarts. The original Join port is restored for the subsequent forest regression. |

The case verifier checks native readbacks, personal pickup flags, independent process identities, native save and screenshot exports, signed ledger and journal evidence, and the receipt at the exact cut point. Each successfully verified case writes `results/withdrawal-verdict-<case>.json`. A held case retains the reservation. The real-game evidence does not exercise sudden physical power loss.
