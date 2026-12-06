# Experimental V2 media storage boundary

`LibraryStore.CreateMediaItemV2` and `AttachMediaV2` are internal storage
foundations, not RPCs. Do not expose or wire them into production without
designing and validating an adapter.

The adapter must derive the owner from authenticated server identity, never
trust an owner supplied by the client, and verify that the complete bytes
belong to that owner and match the declared content and media metadata before
calling storage. Storage validates metadata shape only; it does not verify or
retain the bytes. This check also matters on retries: a durable operation replay
does not prove that the media bytes still exist or remain uncorrupted. Recovery
and retry behavior after loss or corruption needs an explicit adapter protocol;
do not acknowledge usable media based solely on the stored operation result.

V1 and V2 use distinct operation fingerprints. Migrating an uncertain V1
operation to V2 with the same operation ID will not replay as a V2 operation,
and using a new ID may duplicate an already committed operation. A safe
cross-version reconciliation/migration protocol is not yet solved; do not
silently translate or reissue uncertain operations.
