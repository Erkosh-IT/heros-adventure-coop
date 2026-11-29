# Read-only team stash protocol v1

Host uses a dedicated IPv4 UDP socket on the configured address and port (default 32182). Join pins its UDP socket to the configured Host address and port. The existing character movement protocol keeps its own wire format, port and lease. The stash worker exchanges only immutable managed snapshots. Unity reads its published view on the main thread. [Implementation](StashLink.cs)

## Datagram layout

All integers use network byte order. GUIDs use the mixed-endian 16-byte representation produced by .NET Guid.TryWriteBytes. Every datagram has a 64-byte header followed by the declared payload and a full 32-byte HMAC-SHA256 tag.

| Byte offset | Field |
|---|---|
| 0 | ASCII HAST |
| 4 | Version 1 (u8) |
| 5 | Message kind (u8) |
| 6 | Payload length (u16) |
| 8 | Shared nonzero campaign GUID |
| 24 | Nonzero Join incarnation GUID |
| 40 | Host session GUID, zero only for Hello |
| 56 | Positive per-sender sequence (i64) |
| 64 | Payload |

The tag covers the header and payload. Derive the key with HMAC-SHA256 using the 16 decoded bytes of the paired 32-hex session token as key and the ASCII string `HAST/stash/1/` plus the campaign GUID formatted lowercase without hyphens as message. The receiver compares the tag in constant time and requires exact datagram and payload lengths. This authenticates possession of the shared secret. Both peers possess it. The snapshots are readable on the wire; the independent character channel retains its previous security properties.

| Kind | Direction | Payload |
|---|---|---|
| 1 Hello | Join to Host | Empty |
| 2 Challenge | Host to Join | Empty |
| 3 Read | Join to Host | Empty |
| 4 State | Host to Join | Full snapshot |

A full snapshot contains revision (positive i64), row count (u8, 0–2), and sorted unique rows of item ID (i32) and quantity (i32). The allowed IDs are 23204 and 27103. Each present quantity is 1–999999. Valid v1 frames range from 96 to 121 bytes. Unknown kinds, oversized/trailing data, malformed rows, and commands sent in the wrong direction are rejected. There is no bag, deposit, withdrawal or ledger mutation opcode.

## Session and recovery

Join sends a fresh random incarnation in Hello. Host reserves one endpoint/incarnation, generates a random session and sends Challenge. Only an authenticated Read echoing that session obtains a full State. On a live lease, accepted messages must have strictly increasing sequence and match the pinned endpoint, incarnation and session. Join polls about every 400 ms. Each eligible answer is a complete snapshot. Newer requests can recover a lost answer without replaying a previous sequence.

The 3200 ms lease expires without a valid exchange. Join hides the cached view, rotates its incarnation and requests a fresh handshake. The surviving Join keeps its revision and content high-water mark in memory and rejects lower revisions and conflicting contents at the same revision even after a Host restart. A freshly started Join learns its initial revision from the Host ledger. The Host retains its own durable snapshot across peer loss. A replacement process opens its configured campaign ledger and creates a fresh session. In this release the Host publishes the immutable snapshot supplied at startup. [Ledger](LEDGER.md)

The managed fixture uses genuine IPv4 loopback datagrams, synthetic stash counts and fresh ports. It covers strict decoding, authenticated invalid histories, nonempty snapshots, restart of each end and byte-exact old-session packet replay from the correct endpoints. [Fixture](protocol-tests/Program.cs) · [Output](protocol-tests/verified.log)
