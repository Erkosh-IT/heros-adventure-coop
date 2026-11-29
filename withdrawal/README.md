# One-pill Join withdrawal

This candidate works with the disposable TheLastGame/GSE Host and Join profiles. The Host starts with a committed 0.9.5 deposit, a verified native Save0 containing one pill and a stash balance of one. The Join starts with its own eligible zero-pill manual save. Both peers enable `[JoinWithdrawal] Enabled = true`. The default is disabled. While roaming on Join, Ctrl+Alt+Home requests one Revival Pill, item 23204. The test bot invokes the same request method.

| State | Available | Reserved | Finalized | Stash revision |
|---|---:|---:|---:|---:|
| Funded 0.9.5 deposit | 1 | 0 | 0 | 2 |
| Host records immutable reservation | 0 | 1 | 0 | 3 |
| Join completes native manual save | 0 | 1 | 0 | 3 |
| Fresh Join process loads that save and Host commits | 0 | 0 | 1 | 4 |

The reservation, funding receipt and terminal commit share the Host's existing authenticated ledger. Join journals intent and authorization before invoking its native bag API. Its local receipt binds the original process, transaction ID, native checkpoint and predicted bag. Duplicate permissions cannot dispatch another native add once the journal is armed. An ambiguous armed or added grant retains the reservation, including after either role restarts. No compensation runs on a timer. The peer is trusted to report its own native proofs. The independent QA verifier compares those proofs to both processes and their exported save evidence.

The read-only stash transport and movement protocol retain their existing formats. A separate authenticated loopback channel negotiates write support against the current stash session at movement port + 3, normally 32184. Mixed-version peers have no shared withdrawal capability. When testing an older Host, keep its own 0.9.5 HostDeposit setting disabled to keep that Host read-only. A 0.9.5 reader refuses a campaign ledger after its first 0.9.6 reservation. Preserve both profiles and the funded checkpoint together for disposable rollback.

The adapter requires a stackable item, an empty target stack and native capacity. It calls the native `GameItemPack.AddItem(ItemData,1,needCheck)` on Join's loaded team bag. At the temple the stock grant passes false for the observed empty, zero-capacity player bag. A positive-capacity destination requires native `HasSpace` and passes true. The adapter leaves the game's capacity field untouched. It verifies the predicted delta, completion of the native manual save and a subsequent fresh party load. The native path can schedule item callbacks. Their behavior for other items or story states is outside this test. The pilot only authorizes a spend against its original transaction proofs. Once the withdrawal is final, a subsequently saved or freshly loaded matching Host bag can publish a read-only empty stash. This terminal view cannot release a reservation or create a credit. Recipient replacement, arbitrary save rollback, forged peer attestations and disk failure are outside its recovery guarantees.

From the repository root, rebuild with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File local/heros-adventure/mod/withdrawal/Build.ps1
```

The two-client controller starts with the pinned 0.9.5 deposit workflow. After funding, `qa/Stage-Upgrade.ps1` and `qa/Drive-Withdrawal.ps1` upgrade both stopped, guest-local copies. The controller preserves the original binaries, validates both sets of sixteen native save files, and retains the funded guest-local image for interruption trials. `qa/Verify-Transfer.ps1` independently checks the exported result. All runtime controls require the original offline Windows Sandbox configuration.

To qualify an archived candidate in a fresh offline lab, run the existing deposit setup and drive in [the 0.9.5 QA instructions](../deposit/qa/README.md) through its independent verifier. Keep the funded guest open. Use the same `$run` for the commands below. Stage the case observer before upgrading either role. The first withdrawal drive closes and restarts the games inside that guest.

```powershell
$m = 'local/heros-adventure/mod'
$q = "$m/withdrawal/qa"
$release = "$m/build/withdrawal-0.9.6-8ad5e847"
$pin = (Get-Content "$release/build.json" -Raw | ConvertFrom-Json).SHA256
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/input/Build.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/cases/Build.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/cases/Stage-Cases.ps1" -Run $run
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/Stage-Upgrade.ps1" -Run $run -Release $release
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/Drive-Withdrawal.ps1" -Run $run
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/Verify-Transfer.ps1" -Run $run -ExpectedSHA256 $pin
powershell -NoProfile -ExecutionPolicy Bypass -File "$q/cases/Drive-Cases.ps1" -Run $run -End
```
