# Host ledger

The Host configures one persistent, randomly generated campaign GUID and retains its paired session secret. Both participants need the same campaign configuration after a restart. The GUID names this playthrough. The plugin supplies the isolated Host profile path separately. Relocating that profile or replacing the pairing secret makes the old ledger unverifiable. Pairing authenticates a trusted peer with the secret. It does not prove the identity of a human or protect against a malicious administrator.

The authoritative file is `<stash root>/<campaign GUID in N format>/ledger.bin`. A sibling `<campaign GUID in N format>.owner` is a persistent, zero-length ownership marker. The Host holds its handle with exclusive sharing for the lifetime of the ledger. Join needs neither that file nor access to the Host filesystem. The initial state is revision 1 with zero rows. The production assembly has no balance-changing API. Real native item transfers require a future transaction design. [Implementation](StashLedger.cs) · [Native transfer requirements](../personal-loot/STASH.md)

## Binary format v1

| Offset | Length | Meaning |
|---|---|---|
| 0 | 4 | Magic and version, hex bytes `57 48 53 01` |
| 4 | 16 | Campaign, encoded with .NET `Guid.ToByteArray()` |
| 20 | 8 | Positive signed 64-bit little-endian revision |
| 28 | 1 | Row count, 0–2 |
| 29 | 8 per row | Little-endian signed 32-bit template ID and quantity. Strict ascending template IDs, only 23204 and 27103, quantities 1–999999. An absent row means zero. |
| End | 32 | HMAC-SHA256 over every preceding byte, checked in fixed time |

The MAC key is HMAC-SHA256 with the 16 decoded pairing-token bytes as key and UTF-8 `Hero.coop.stash.ledger.v1|<GUID:N>|<normalized Host profile>` as input. The profile is the full path, trimmed of trailing separators and uppercased invariantly. The minimum ledger length is 61 bytes and the maximum is 77. Each reopen checks length, format, campaign, MAC and all row invariants before exposing a snapshot. The same checks apply to an empty file image representing revision 1. A zero-byte primary is corrupt.

## Creation, interrupted writes and restart

1. Explicit bootstrap is permitted only for an absent campaign directory and absent ownership marker. The Host first claims the marker using exclusive creation. An existing campaign always takes the validation path, even if bootstrap remains selected.
2. The writer prepares the complete authenticated image in a uniquely named, same-directory pending file, flushes it with write-through, then atomically renames it for first publication or replaces the committed file for a subsequent revision. A successful synthetic commit increments its expected revision once and reopens the committed image to verify it. Production creates only the initial empty state.
3. A pending file is never authoritative. With an intact primary, recovery reads the last published revision even if pending bytes are newer or truncated. A missing, malformed or corrupt primary leaves that campaign unavailable. The evidence survives for inspection. A crash before the first publication also leaves an incomplete campaign closed. Housekeeping of abandoned pending files is outside this implementation.
4. A Host restart reacquires the exclusive handle and verifies the durable image. With Host unavailable, Join has no authority to generate an identity, reset a corrupt ledger or elect a replacement. A valid older ledger restored by an administrator, simultaneous loss of both the ownership marker and ledger, or power loss beyond the underlying filesystem guarantees can defeat local rollback detection. Checksums authenticate a file; they cannot establish that it is the latest backup. There is no shared atomic commit with either native Save0.

The storage fixtures exercise synthetic nonempty state, stale revision rejection, bounds, wrong token and profile, interrupted-write residue, missing and corrupt primary and restart. The fixtures never load either game's inventory. [Fixture source](ledger-tests/Program.cs) · [Executed checks](ledger-tests/evidence-e9461df4/checks.txt)
