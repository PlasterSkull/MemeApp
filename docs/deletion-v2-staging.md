# Local library deletion V2: staging

This stage adds the V1 capability gate, a unified owner-scoped V2 page, and
an internal server-side logical deletion operation. No public deletion RPC or
UI is provided; replicas are not updated and media is not removed. V2 clients
must scan the unified page and restart the entire scan when its owner version
changes. Tombstones have null tags and media and a new revision.

An owner with any tombstone cannot use the V1 library reads or writes,
including retries of operations that previously succeeded. Other owners are
unaffected. Authentication and direct media transfer are not library sync.

The gate and V1 library operations share a SQLite transaction. Writes use an
immediate transaction and serialize with deletion across connections. Reads
use a deferred read transaction: the gate and data come from one snapshot
without unnecessarily taking a reserved writer lock. Delete records a durable
owner-scoped operation result, tombstone, and owner version
atomically. A stale base revision produces a durable conflict. A later delete
of an already-deleted item is also a conflict; retrying the original operation
returns its original result. Retained metadata and media are not erased.

An attachment now advances the item revision while retaining its previous tag
revision for legacy merges. A once-only migration similarly advances each
existing live media item's revision and owner version, invalidating older
pre-migration deletion bases. Previously recorded operation results remain
unchanged. The migration and attachment do not remove media.

The gate cannot revoke a V1 response or snapshot already fetched before a
deletion. In WAL mode a read transaction whose snapshot precedes deletion can
also finish with that old snapshot after the deletion commits. A legacy replica
may therefore continue to display stale data; later library sync calls fail
closed, but direct media reads and previously downloaded bytes remain accessible.
This is not a guarantee of deletion propagation or remote erasure.

Do not expose deletion until a deletion-aware replica exists, including its
offline edit/delete conflict handling. Older server binaries without this gate
or attachment revisioning must not access the same database after migration.
