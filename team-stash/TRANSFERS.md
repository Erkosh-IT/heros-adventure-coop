# One-pill native transfer pilot

The first proposed transferable item is one ordinary Revival Pill, template 23204. Each deposit or withdrawal needs a durable operation record on the Host and on the participant whose native bag changes. Transfer eligibility is separate from the 0.9.4 synthetic ledger catalog. [Ledger format](LEDGER.md) · [Item identities](../collectibles/Catalog.cs)

## Native findings on the pinned TheLastGame build

* Read the local party bag through `PlayerTeamManager.TeamInventory`. Its contents expose individual template IDs, stack counts, equipped-character references, forbidden flags and modifier data. The native item definition has an `IsStackable` field and the bag has `Capacity`. Record the complete bag, equipment and shortcut associations before and after each pilot operation. A count by template can hide multiple inequivalent stacks. Process-local pointers cannot identify an item after reload. [Native fields](../pickup/research/native-fields.txt) · [Stock count implementation](../pickup/research/native-inventory.txt)
* `PlayerTeamManager.RemoveItem(itemId,count,hasLog)` at RVA 0x8EC140 reads the bag count, has branches that can fire a game event and delegates to `GameItemPack.RemoveItem`. The ID overload looks up an instance and calls the instance overload. The alternative `TakeItem(instance,count,hasLog)` at 0x8EDBB0 uses `TakeItemFromLib` and checks validity of the result. Qualify the manager removal on a single ordinary pill stack. Require a successful return and actual native bag readbacks. Audit listeners, shortcut changes, unrelated items, personal flags and XP at this boundary. [Pinned native calls](native-transfer-calls.txt)
* `GameItemPack.AddItem(itemId,count,needCheck)` resolves the definition and calls the data overload. The latter can call `HasSpace(itemData,count)`, construct forge modifications and notify listeners. For withdrawal, qualify `HasSpace` and `AddItem(...,true)` with empty/full bags, existing stacks and stack limits. Verify whether an existing stack can merge in a full bag. The game's stock `PickupPack` can issue exploration XP and logs. A stash withdrawal needs a separately validated bag operation. [Add and capacity calls](native-transfer-calls.txt) · [Stock pickup side effects](../pickup/research/native.md)

Reject equipment, unique, modified, forbidden, quest, owner-bound or unrecognized items, multiple candidate stacks and currency. Validate the specific pill template, metadata, quantity and capacity in a real bag. Any unresolved eligibility condition keeps the transfer disabled.

## 0.9.5 deposit

1. **Capture the preimage.** Require a newly loaded complete native manual Save0 on the paired campaign, an unambiguous ordinary stack, protected native bag access, a full pre-transfer manifest and native decoded contents. Serialize one transfer per participant. Establish that other native inventory mutations between dispatch and verified save can be excluded or detected, including spending and reacquiring the same pill. Hiding a menu alone cannot exclude scripted mutations.
2. **Authorize.** On explicit user request, authenticate the campaign and actor using a separately versioned, size-bounded stash message. Validate revision, stash headroom and quantity exactly one. Persist the unique operation ID, immutable payload and authorization before replying. Identical retries return the stored transaction status. Reject ID reuse with different fields. Pending deposit credit remains unavailable.
3. **Remove one.** The participant flushes a local intent record before the one authorized main-thread call. From a pre-count of two pills, require the selected stack and entire bag to show exactly one removed and require the other player's bag, unrelated inventory and flags to remain intact. Record native call result, before/after and mutation history. A rejected or ambiguous removal cannot credit the stash.
4. **Verify durable removal.** Run the ordinary native save. Require a complete descendant generation with no save errors and a full member manifest. A fresh process must load that generation and verify the saved stack delta against the operation-bound observations. Bind campaign, actor, operation, slot, generation and bag proof. A matching absolute count, file timestamp or wire acknowledgment alone cannot establish provenance. This assumes an honest paired adapter. [Known torn native save](../recovery/research/native-checkpoints.md)
5. **Commit once.** Atomically publish the verified proof digest, credited stash balance, incremented revision and terminal operation receipt in the Host ledger. Only now can another player withdraw this pill. Keep durable deduplication across restart. An upgrade to the ledger schema must preserve the old file and fail closed on incompatible input.

## 0.9.6 withdrawal

Persist a reservation against one available pill on the Host before authorizing native addition. A competing request must see the reduced availability. Validate the original recipient's complete checkpoint, stack and space. Record native intent before one checked add, verify the exact positive delta, then require a successful native save and fresh-process load. Consume the reservation and publish the terminal receipt atomically. From one pill in stash and zero in Join's bag, the confirmed outcome is zero available, zero reserved, Join one, and an unchanged Host bag.

## Crash and reconnect decisions

| Last trustworthy evidence | Deposit | Withdrawal |
|---|---|---|
| Host authorization persisted, peer unreachable | Keep pending with no credit. | Keep reservation unavailable. |
| Positive proof that authorization was permanently cancelled before dispatch | Persist terminal cancellation by operation ID. | Release reservation in the atomic cancellation publication. |
| Native dispatch began, result uncertain | Hold. A second removal or automatic refund could destroy or duplicate a pill. | Hold. No second grant or release to a different claimant. |
| Native bag changed in memory, then save failed or participant exited | Require native reload, generation and mutation history. Resume only if a complete untouched preimage proves the effect was lost and an exclusive retry is safe. Otherwise keep the original operation for recovery. | Same, including retention of the original reservation. |
| Complete native proof available, Host stopped before ledger commit | Reconnect to the original Host ledger and submit the same verified proof to credit once. | Consume the original reservation once on proof. |
| Host committed, reply lost | Re-send terminal result and revision. | Re-send terminal result and revision. |
| Partial write, consumed/replaced stack, restored backup, missing ledger or inconsistent evidence | Freeze this operation, preserve all files and report the disagreement. | Same. A timeout cannot release a potentially exercised reservation. |

## Acceptance gates

First qualify native remove and add separately on disposable profiles. Test zero quantity available, full inventory, failed or partial calls, modified or forbidden examples, unrelated item changes, save/reload and complete metadata readback. For 0.9.5 require **one actual native deposit** with each role as depositor in two real games. Stop each participant or Host across native apply, Save0, fresh verification and Host publication. Drop and replay authorizations, proofs and terminal receipts. Require native counts, journal states, ledger bytes, process exits and fresh-process reload evidence. Include a negative test with an ambiguous native save. For 0.9.6 repeat for withdrawal and simultaneous claims on one remaining pill. Each game, the operation journals and the Host ledger have independent durability boundaries.
