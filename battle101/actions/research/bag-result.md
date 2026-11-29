## Starter inventory evidence

The 044 pre-battle stock team bags had complete native canonical digests from `NativeStashBag.ObserveBag`. Reproducing that byte layout with 64-bit little-endian integers gives a match on each role.

| Field | Host | Join |
|---|---:|---:|
| Native pack capacity | 0 | 0 |
| Currency entries | 1 | 1 |
| Currency key 0 balance | 0 | 0 |
| Shortcut count | 0 | 0 |
| Non-pill rows | 0 | 0 |
| Revival Pill item 23204 | 2 | 0 |

Host bytes encode `[0,1,0,0,0,0,23204,2]` and yield `B513FC1C27F7F8A7AF42597B1C57190FE555C90DD0D63E80528034D48F5C6205`. Join bytes encode `[0,1,0,0,0,0,23204,0]` and yield `B93C69DBC18060369D5C3935C0A77C21C277264B162167FA6C174A34D990270F`. The shortcut, currency, row and stack counts are explicit in the original serializer. A visible Hidden Weapon command cannot establish possession. No thrown weapon or spendable currency exists in these native bags.

[Host native readback](../../../build/thelastgame-dual-4f494ded87/results/npc99-044-Host/BepInEx.log) · [Join native readback](../../../build/thelastgame-dual-4f494ded87/results/npc99-044-Join/BepInEx.log) · [Serializer](../../../playable98/native/NativeStashBag.cs) · [Reproduce both hashes](Check-StarterEmptyBag.ps1)
