# Experimental combat candidate

Build from the repository root. Fast runs the combat controller, observation and action wire fixtures, loadout codec and stash regressions.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/qa.ps1 -Version 0.10.0 -Tier Fast
powershell -NoProfile -ExecutionPolicy Bypass -File local/heros-adventure/mod/battle100/Archive.ps1 -Reproduce
```

The Diagnostics core defaults to battle disabled. In the offline paired lab use `[Battle] Enabled = true` on both clients and retain the ordinary Host/Join loopback settings. The observation channel uses movement port + 4. F9 accepts a specific encounter for observation. Once a live sample has arrived, F10 volunteers the local starter loadout. An encounter change or conflicting descriptor invalidates the binding. Native health, position, turn, resources, status and the terminal outcome are sampled on Host and replicated to Join.

The optional BattlePilot uses the disposable two-profile grocery duel harness. Its separate authenticated channel uses movement port + 5 and binds a stock action to one temporary, non-AI ally. The actor belongs to this encounter. Join's native character stays in its own world and its save remains personal. The pilot requires the standard test accounts and offline Sandbox. Read the dated results for the tested DLL pair and exact scope before deployment.

[Native combat findings](native/FINDINGS.md) · [Personal objective observations](evidence/Story.md) · [Candidate and runtime evidence](../build/battle-0.10.0-247fe3ff/RESULTS.md)
