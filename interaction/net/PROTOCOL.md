# Shared door over the v2 position link

The four-argument `DiamondLink` constructor leaves the extension off. With a validated `DoorTarget`, the guest sends its capability string in Hello. The Host echoes it in Welcome only if both ends opted into the same map, building, door, anchor and reach. Position-only and 0.8 peers can exchange ordinary v2 positions. Door payloads require a negotiated session plus fresh same-map reports from both players. The existing 512-byte receive limit still applies.

## Delivery

Guest Reports carry the exact map/building/door, a monotonically increasing request ID, an expected revision and an absolute desired open state. One outstanding request is repeated on each heartbeat until an authenticated Snapshot acknowledges that ID as accepted or rejected. The Host checks session, actor, sender endpoint, map epochs, packet order, expected revision and distance from the initiating actor's last committed cell. Actions are authorized on the main thread after these checks. A second request for the current open state makes no native call. Requests for a different state at an old revision are rejected.

Host Snapshots repeat the authoritative Boolean and revision, last originating actor and most recently completed guest request. A guest acknowledges the new applied revision only after its native readback agrees or a replica callback succeeds. Until then the Host cannot accept another change. If occupancy or another native guard temporarily prevents replication, the guest retries after 300 ms. A host-side callback returning false acknowledges the request as rejected; it never advances the revision. Acknowledgements let packet or result loss recover on subsequent position heartbeats.

The three-second lease, a new peer session or either side's map generation invalidates outstanding requests. Reconnecting creates new request IDs scoped to the new session, and the guest reads current Host state. The host revision is retained in memory for that link's lifetime. Independent native changes observed on the Host generate a new revision. A delayed packet from a prior connection or map cannot change the active door.

## Main-thread adapter

- Publish the actual native actor's current map and committed cell, or call `ClearLocal` on loss of roaming.
- Call `Door.Pump(observedOpen, apply)` with a checked native read of the allowlisted object. Pass null when the target cannot safely be resolved. The worker has no Unity references.
- Read `Door.Negotiated` for a currently live, same-map opted-in peer. `TryRequest(desired)` queues one locally authorized absolute intent when both the local readiness check and revision acknowledgement permit it.
- The `apply(DoorOperation)` callback receives the initiating actor, desired state, revision, request ID, both positions and whether this call is replication. Enforce the game-specific constraints, including cell classification, permission, occupancy, closure ownership and immediate native readback. Return false on any failed prerequisite. The callback executes on the calling main thread under the link's short-lived state lock; it must not block waiting for network I/O.
- `KnownOpen`, `Revision`, `Pending` and `LastEvent` support diagnostics. A negotiated connection does not by itself prove native object availability or successful gameplay changes.
