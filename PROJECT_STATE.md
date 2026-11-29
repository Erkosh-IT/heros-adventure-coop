# Hero's Adventure co-op

## Build identity and architecture

TheLastGame/GSE, Windows x64, Unity IL2CPP 2020.3.13f1c1, BepInEx 6.0.0-be.793. The main executable SHA-256 is `BA881FE6FE0C49AD803D63617697D9AF3812005FC24C7179503962416B7B0174`. The native assembly SHA-256 is `B1BC55217BBD30682DA9370C0A8FFEB7A5C8847618E9B529B42CC001996572D7`. Cached managed wrappers are under `../offline-inspector/interop`. Use the full build manifest for deployment.

| Directory | Responsibility |
|---|---|
| net, character | Authenticated session and sequenced positions, map epochs, main-thread character presentation |
| personal-loot, collectibles | Native interactions and independent collected flags. The temple stove on map 1301 gives two Revival Pills (23204). |
| team-stash, deposit | Host ledger, read-only snapshots, native Host deposit and fresh-save proof |
| withdrawal | 0.9.6 native Join bag, authenticated withdrawal messages, reservation and finalization |
| replay97 | Bounded interrupted-withdrawal recovery and incremental candidate build |
| recovery, dual | Save0 content proofs and automated separate-process Host/Join lab |
| interaction/research | Authored map targets, native interaction dispatch, collider and door side effects |

The write pilot uses one Revival Pill and trusted paired clients. A native call to `GameItemPack.AddItem(ItemData,1,needCheck)` uses the loaded team bag. The stock temple grant permits the observed empty zero-capacity party. Other positive-capacity destinations require the native capacity check. Save0 proof covers sixteen members. Finalization requires a different Join process to load the complete saved generation. The stash publishes available balance at movement port +1 and negotiates writes at +3. Defaults are 32181, 32182 and 32184 respectively.

## Archived release DLLs

| Version | SHA-256 | Scope |
|---|---|---|
| 0.8.0 | 6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20 | Character baseline |
| 0.9.0 | 2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64 | Shared stove proof |
| 0.9.1 | 6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350 | Multiple collectible targets |
| 0.9.2 | 21D9FDAB43BC945E027445BBC6E90F4876A159E4682C688AA17148D67825CB24 | Journal and torn-save detection |
| 0.9.3 | D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E | Independent personal loot |
| 0.9.4 | BD9C91ED909C06F1E05DFC1DB03D9135EFB18631FAAF35690A4A666497A27CAB | Durable read-only stash, partial runtime coverage |
| 0.9.5 | 1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A | Native Host deposit |
| 0.9.6 | 8AD5E84794FF42A6D54F3840B2EFB2603820BF399B2B0351703A9666F945DB10 | Native Join withdrawal, fresh reload 1 Host / 1 Join / 0 stash |

The 0.9.6 tests established an interrupted, unsaved Join grant left the original reservation held. See the [baseline verdict and evidence](build/withdrawal-0.9.6-8ad5e847/RESULTS.md). Uncertain partial saves, key loss and replacing a profile require separate treatment. Arbitrary quantities, repeatable transfers, general native event replay, quests and combat remain open.

## 0.9.7 verified recovery

Recovery build `8F46D67A287B214041BDA8CC3CC4A03F0906C05C83FFABB7BE6E10747FF2E8C6` adds one replay opportunity for a legacy Added receipt under an unchanged native preimage. Host binds its reservation to one fresh Join process. Join must journal that binding before the native add, finish Save0 and prove the saved bag in a third process. A second interruption after binding leaves the reservation outstanding. [Source archive](build/replay-0.9.7-8f46d67a/source-0.9.7.zip) · [Focused tests](build/qa97/20261122-162239-ca7c3b9f/result.json)

All tiers use `tools/qa.ps1` from the repository root. Fast runs the real controller against a test bag and the real loopback wire. Integration runs two native clients against a funded test checkpoint. Release also rechecks archived binaries, deterministic compilation and the torn-save hold in a fresh lab. The compile cache verifies game fingerprints, generator inputs, generated wrappers, compiler and references. A fresh runtime installation generates its own BepInEx interop cache and retains it between game launches. The offline inspector's wrappers are compile references.

The physical desktop target adds a hash-pinned Windows policy check before allowing a stash writer with active network adapters. It uses the same recovery sources. Its distinct digest identifies exactly which host policy was tested. [Desktop build](replay97/desktop-build/Build.ps1) · [Deployment plan](replay97/desktop/Manage-Desktop.ps1)

**Physical desktop smoke passed** on DLL `6D9B801BC078B32008B6F23D680AF59C7B89E8576D9E59AA29511026DA7C6611`. Both standard roles loaded the plugin, negotiated one live localhost withdrawal session, saw the same empty stash at revision 1, and closed normally. To repeat on this provisioned PC, run `powershell -NoProfile -ExecutionPolicy Bypass -File local/heros-adventure/mod/replay97/desktop-smoke/Run-DesktopSmoke.ps1 -CandidateHash 6D9B801BC078B32008B6F23D680AF59C7B89E8576D9E59AA29511026DA7C6611` from an ordinary desktop console and supply each role's credential locally. Cold runtime generation can use `-TimeoutSeconds 600`. Physical gameplay transfers are outside this smoke test. [Process and session proof](build/desktop-smoke-dbd34cf90b85445e872d48851f3a4944/result.json)

Two independent real game clients passed cases C and Mid. C ended with one pill on each player, an empty stash and exactly one finalized receipt. Mid retained the existing reservation after a partial native Save0. An independent recheck can reuse the completed lab with `tools/qa.ps1 -Tier Release -VerifyRecorded -Run local/heros-adventure/mod/build/thelastgame-dual-d56e106c2c`. [Native evidence and screenshots](build/replay-0.9.7-8f46d67a/RESULTS.md)

## 0.9.8 verified playable stash fixture

The two 0.9.7 hashes above remain separate release pins. The desktop build adds the DesktopBuild policy hash and substitutes a scoped Windows policy check for the offline-only adapter check in StashRuntime. The receipt, native inventory and renderer sources are common to both builds. The 0.9.8 candidate uses one binary for both supported test environments.

`playable98/StashPanel.cs` implements the clickable Team stash tab and Ctrl+I toggle. `playable98/authority` owns receipts, reservations, snapshots and reconciliation. `playable98/native` calls the native inventory methods and reads the native Save0 generation. The current allowlist contains only stackable Revival Pill 23204. Personal world loot remains independent. Each commit still requires a different game process to load the actor's saved generation. The Host holds an uncertain receipt and its reservation.

Use `tools/qa.ps1 -Tier Fast` for development and `-Tier Integration` for the provisioned physical test accounts. Release uses an offline disposable Sandbox for interruptions. [Candidate and source](build/playable-0.9.8-2ab25ead) · [Fast result](build/qa98/20261122-182020-67ebc6a2/result.json)

The four sequential native transfers passed in two separate campaigns, on the standard-user desktop and in Sandbox. The Sandbox also passed the interrupted-grant replay, personal loot and map tests. [Receipts, screenshots and limits](build/playable-0.9.8-2ab25ead/RESULTS.md)

## 0.9.9 independent native NPC interactions

The TheLastGame/GSE candidate is `B671DF0D281A4ED7FB34C11FE347AFCD21D40797776183F3D7C924B27DC0EEE4`. Two independent Windows game processes passed the grocery-shopkeeper dialogue integration. Both players could open the same NPC's native menu, view Info independently, close it and continue roaming. During each conversation, the peer moved and the speaker's game displayed its walk/idle transition. Stock first contact changed only the greeting character's observed relationship data. After saving, separate processes reloaded their own inventory, relationship, story, tag and faction observations. [Scope and evidence](build/npc-0.9.9-b671df0d/RESULTS.md)

`npc99/runtime/StashPanel.cs` makes the stash yield local input through the greeting, native choices and character preview. Position packets carry no conversation or personal progression. `npc99/native`, `npc99/qa` and `npc99/regression` are disposable QA tools. For recorded or live NPC tests use `tools/qa.ps1 -Version 0.9.9` with the appropriate tier. Use an explicit version to repeat an older milestone. [Native dialogue findings](npc99/native/FINDINGS.md) · [First-battle observation points](npc99/research/encounters.md)

## Permanent multiplayer progression design

Players choose when to cooperate, separately for each activity. They can follow identical stories and sects, explore different locations, pursue opposing factions, and reunite to help with either character's battles and objectives. These are requirements for future NPC, combat and quest work. The verified implementation covers personal loot, shared stash transfers and ordinary local NPC interactions.

| State domain | Owns | Application rule |
|---|---|---|
| `PersonalCharacterState` | Sect, martial arts and cultivation, attributes, reputation and relationships, quests and flags, story choices, native bag and personal collectibles | Each character's native save owns these values. Dialogue choices and exclusive quest rewards apply only to the eligible character. |
| `CooperativeEncounterState` | Encounter identity, participants, enemies, combat actions, shared outcome, eligibility decisions and per-character receipts | Resolve one battle or objective once. Match its outcome against each participant's own active objectives and prerequisites. Record which objective and reward each earned. |
| `SharedWorldState` | Explicitly shared interactive objects, persistent common-world changes and encounter consequences, Host-authoritative team stash | Publish only the named shared change. A persistent world consequence needs its own rule when the participants' story branches differ. |

### Completion and rewards

* Two eligible participants defeat one boss. Both obtain their own native objective credit and legitimate individual quest rewards from that encounter. Neither has to repeat the fight.
* A Sect B character can help a Sect A character. Only the eligible owner advances the exclusive Sect A quest. If the helper has a different eligible objective against that enemy, the same outcome advances it too. Repeat the case with Join as the owner. Participation alone transfers no membership, relationship, reputation or story choice.
* Keep ordinary combat drops and assistance rewards under separately specified rules. Personal world loot remains independently collectible by each eligible character. Only voluntary deposits and withdrawals move transferable items through the shared stash.
* Persist the encounter outcome and per-character entitlements. A stable entitlement must identify the character and native objective instance or reward stage as well as the originating encounter. Deduplicate both redelivery of that encounter and repeated completion of the same entitlement. Verify each native save's credit and reward separately on reload and reconnect. Hold an ambiguous delivery for reconciliation.
* Investigate native exclusivity, faction hostility and branch-dependent world changes per interaction. Define what a helper can participate in and which common-world consequence, if any, can apply. An unresolved conflict leaves each character's native progress intact.

### Roadmap and acceptance

| Target | Scope | Acceptance |
|---|---|---|
| 0.9.8 | Interactive shared stash and repeatable transfers | Verified for Revival Pills in the desktop and Sandbox campaigns above. |
| 0.9.9 | Independent NPC interaction foundation | Verified for the ordinary grocery-shop conversation on map 20310, in both owner roles. See the test scope above. |
| 0.10.0 | First real cooperative battle | Both independently controlled characters participate in one native encounter and observe one outcome. |
| 0.11.0 | Eligibility-based cooperative quests and per-player rewards | Verify a shared objective, a sect-exclusive objective in both owner roles, and different eligible objectives from the same encounter. Check exact native credit and rewards after retry, reload and reconnect. |

For 0.10.0, trace one native battle from `StoryManager.StartBattleEvent` through `BattleManager.BattleComplete` to `StoryManager.OnCommonBattleEnd`. Capture each participant's own eligible objective before entry and its native state after the outcome. Story-branch identity across maps, quest credit and reward persistence still need real-game evidence. [Encounter research](npc99/research/encounters.md)

## 0.10.0 experimental grocery duel

The combat prototype lives under `battle100/`. The Host runs the native friendly duel with shopkeeper 20047. The second Wulin process volunteers its own bounded starter loadout and receives the Host's native combat state. The optional offline pilot materializes a distinct, temporary, non-AI ally using the combat factory. The three-actor roster and scheduling of the new fighter were verified in native readbacks. The full results identify the exact core and pilot pins and which actions actually ran. The previous verified gameplay baseline is 0.9.9. [Runtime results](build/battle-0.10.0-247fe3ff/RESULTS.md)

The guarded BattlePilot is `AA8DBB8F29403AEBE3E92244E61465295F4BC317A1432845533694D8DBAED75D` with Diagnostics `247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79`. Two independent processes proved one native guest Wait, owner-only control, turn handoff, common defeat and safe held reconnect. Host's normal defeat exits to title. Continue restored the byte-identical original disposable save. Guest attacks, a shared win, Join-side battle presentation and cross-player quest credit remain open. [Primary two-client verdict](build/thelastgame-dual-4f494ded87/results/battle100-primary-verdict.json)

## 0.10.1 native cooperative victory

The opt-in battle companion pin is `B6EBA4305ED57D3B5273532B645EA8471E0DA93ADF6F8917F4011DB2CF5B8633` with the unchanged 247FE3FF Diagnostics core. Two independent Wulin processes dealt native damage to resident 20841, observed one Win, returned to roaming and moved independently. The Join fighter is a bounded temporary starter. Join uses a custom combat panel. Combat is local-loopback only. NPC or quest progress remains personal.

`battle101/actions` owns authenticated per-turn inputs, `battle101/native` owns native movement and skill 40201, `battle101/ui` owns Join presentation and `battle101/qa` drives the real games. Run `tools/qa.ps1 -Version 0.10.1 -Tier Fast` for source checks. Supply `-Run <lab> -VerifyRecorded` for Integration or Release on the staged hashes. See the [candidate and acceptance matrix](build/battle-0.10.1-b6eba430/RESULTS.md) for measured results and outstanding limits.

For a combat change, search within `battle101` and the named dependencies in its build manifest. From the repo root, `rg --no-ignore-vcs <pattern> local/heros-adventure/mod/battle101/actions local/heros-adventure/mod/battle101/native local/heros-adventure/mod/battle101/ui` retains the combat-specific ripgrep exclusions. Fast checks the cached DLL against the exact source, compiler, core and references, uses the SDK's incremental build for all three focused test projects and reports per-suite timings. Recorded Integration verifies the archived deployment, prior Fast result and real PID-bound evidence. Stage a changed DLL and run the two-client scenario to obtain new evidence.
0.10.1 Release passed for the supported starter encounter, including post-victory native reload, held mid-battle reconnect and the loot/stash regression. Strict total Join registry equality failed during normal visitor creation. Both fresh profiles excluded the temporary fighter.

## 0.10.2 learned skill candidate

The 0.10.2 BattlePilot adds skill-qualified attack tickets and native ownership, range and cost validation for the volunteer's rank-one Luohan Fist. Fast and two-client Integration passed. The 0.10.1 release remains the archived baseline. [Artifacts, fixture limits and readbacks](build/battle-0.10.2-c14ed503/RESULTS.md).

0.10.2 subsequently passed Release for the bounded learned-skill encounter. Post-victory resaving and the cause of in-memory graph changes remain unverified. [Release evidence and 0.10.3 plan](build/battle-0.10.2-c14ed503/RELEASE.md).

## 0.10.3 two-skill combat

Release passed for Join's level-one profile with skills 40201/1 and 40202/1. Both native casts damaged the physician on successive turns. Both personal saves round-tripped after victory, including their distinct graph rows. BattlePilot SHA-256 is `D9CC7369B3602E8C04D2D35DA09CCD2559BDE7B3750E6D2A708AB6E0C3FAAF52`. Use `tools/qa.ps1 -Version 0.10.3 -Tier Fast` for focused checks. [Scope, screenshots and native evidence](build/battle-0.10.3-d9cc7369/RESULTS.md).

## 0.10.4 multiple native builds

Release passed for two separate Join profiles on the same DLL. Luohan Fist ranks one and two project with rank-specific native martial modifiers and validated fatigue states 18 and 19. Rank two completed the physician duel and post-victory native save/reload. Rank one passed a separate native projection control. Gear remains restricted to the tested pair. [Build matrix, evidence and exact pin](build/battle-0.10.4-2857fc8e/RESULTS.md).

### Compact stash and combat UI

The UI companion for TheLastGame/GSE passes Release with the archived 0.10.4 pilot and its existing core. [DLLs, source and gameplay evidence](build/ui-overhaul/pair-2e2531b2/RESULTS.md). [UI source](ui-overhaul). Ctrl+I opens the compact personal/shared item view. Only native Revival Pills (23204) support transfer. The Join bar uses original Host-authorized offers and native skills. The existing protocol, native inventories and personal progression retain their 0.10.4 behavior. Focused QA uses tools/qa.ps1 -Version UI. Set -Tier Integration or Release and -Run to the pinned two-process run named in the report to verify recorded evidence.

A separate [narrow-screen candidate](build/ui-overhaul/pair-d3c225ec/candidate.json) moves the stash below the quest tracker and enlarges its labels on short backbuffers. Its 1024×576 live check passed. Full gameplay Release acceptance applies to the preceding pair.
