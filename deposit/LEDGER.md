# One-pill Host ledger

The candidate uses a fresh campaign ledger separate from the 0.9.4 store. It supports one Host deposit of one ordinary Revival Pill (23204) per paired pilot campaign. A zero-row revision-1 snapshot represents the initial state and every pending transaction. One terminal receipt represents both the credited pill and revision 2. There is no second publication step that can separate the receipt from its credit.

| Durable phase | Evidence required to advance | Effect on restart |
|---|---|---|
| Empty | Unique request ID, originating game incarnation, pre-save digest, pre-bag digest and distinct expected post-bag digest. The game adapter must first qualify the Host, bag and slot. | A new qualified request may reserve the single transaction. |
| Intent | The originating process must return from native removal and independently read the predicted post-bag. Only the caller that created the durable intent may dispatch the native removal. | Retain intent. Never issue another removal, even when the observed inventory still resembles the preimage. |
| Removed | The same process must verify the expected bag and supply the completed native checkpoint digest. The new generation must differ from the pre-save digest. | Retain the receipt without credit. A replacement process cannot invent a missing save attestation. |
| Saved | A different game incarnation must genuinely load the same native checkpoint and independently read the expected bag. | A matching fresh reload can complete the original operation. Mismatches leave the operation pending. |
| Committed | Terminal. An identical proof replay returns the existing result. A second transaction cannot begin. | Reopening the ledger restores exactly one stash pill at revision 2. |

The native adapter is responsible for proving where digests came from. SHA-256 equality alone cannot establish provenance. A durable hold can leave an already removed pill pending and unavailable. Do not compensate automatically.

## Storage and trust boundaries

The primary is an authenticated little-endian binary file. It contains format magic/version, the campaign GUID and the phase byte. A nonempty receipt adds the transaction and origin GUIDs and three 32-byte preimage/expected-image digests. Saved and Committed phases include the verified native slot digest. The complete file, including HMAC-SHA256, is 53, 181 or 213 bytes. The key binds the pairing secret, normalized Host profile and campaign in a domain separate from 0.9.4. The profile path and pairing token remain outside the ledger. Initialization requires explicit enrollment, an absent campaign directory and an absent ownership marker.

A single Host holds the exclusive ownership marker. Each transition revalidates the primary, writes an authenticated temporary file in the same directory, flushes it, atomically replaces the primary, and verifies the resulting bytes by decoding the receipt. An I/O failure disables further writes through that handle. A new opener uses only the authenticated primary. Missing or corrupt storage fails closed. Loss or rollback of an entire campaign, out-of-band native slot restoration, malicious participants and storage devices that do not honor flush guarantees lie outside this durability model.

The [fixture output](ledger-tests/evidence-fb694dca/checks.txt) includes 26 state and evidence checks, followed by four separate writer-process kills immediately after publication. All proof hashes and native state in these tests are synthetic. Abrupt native game shutdown during Save0, physical power loss and real two-client outcomes require separate evidence.
