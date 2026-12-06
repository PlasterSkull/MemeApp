# Local library deletion V2: staging

This stage adds the V1 capability gate, a unified owner-scoped V2 page, and
an internal server-side logical deletion operation. No public deletion RPC or
UI is provided; media is not removed. An unwired internal V2 replica downloader
and additive tombstone table now stage snapshot handling. The production sync
path remains V1. V2 clients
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

The internal replica now stages an immutable V2 delete request and records its
typed result durably. A request requires a V2 replica and a clean, published
item; unresolved tags, tag operations, publication and tombstones block new
requests. Retries reuse the operation ID and base revision, including after a
restart or a later local edit. Unknown outcomes remain pending. Acknowledged
deletions retain metadata, subsequent local edits and media; conflicts retain
both local state and the server result. Results are immutable and repeated
identical acknowledgements are accepted. Neither conflict resolution nor a V2
write transport is implemented: callers must coordinate any internal sending,
and must not infer success from a downloaded tombstone. Delete records also
block normal V2 snapshot installation; the experimental unsynced-work opt-in
retains them and is not production-ready.

The staged replica retains tombstoned items, pending operations, existing tag
conflicts and media; a tombstone blocks retry and tag-conflict resolution.
Dirty live items are retained unchanged, so their newer remote state is not
yet reconciled. The table is additive for older replica databases; older client
binaries do not understand it and must not reopen a V2-staged replica. V2
initial completion, presentation, conflict resolution, write protocol, and
end-to-end integration are not implemented. A stable scan never treats absence
as deletion. Do not enable deletion or switch the sync protocol yet.

The V2 marker and snapshot are committed together after a successful scan and
media verification; failure or cancellation before commit leaves a V1 replica
in V1 mode. Once committed, updated V1 sync, publication and download refuse
that replica. A path-based exclusive lock coordinates these paths with the
asynchronous transition across cooperating processes.
All processes must use the same canonical database path and updated binaries;
aliases, old binaries, direct API calls and noncooperating processes bypass the
lease. Do not delete the lock file while any process is running. V2 pull is
limited to 10,000 entries and requires bounded verified cached media; corrupt
cached originals are quarantined on successful recovery. The private media
directory must not be modified concurrently by untrusted processes. Dirty live
entries still need full reconciliation before V2 can be enabled in production.

By default, V2 installation fails atomically if there are unpublished items,
pending operations, unresolved conflicts, or unprepared local edits. V1 stays
available. The explicit `allowUnsyncedWork` experimental opt-in permits a
test caller to persist tombstones alongside that work, but intentionally
strands it because V2 writes and conflict resolution do not exist; it must not
be enabled in production. A live entry cannot omit previously cached media,
even at a later revision, without a defined media-removal protocol.

The lease is acquired by the provided sync, publish, download and transition
entrypoints, not by arbitrary direct calls to the API or individual store
methods. Those calls must be externally coordinated. Separate store instances
and processes using the same path contend through an exclusive file lock:
unlike same-instance asynchronous waiting, contention fails immediately with
an I/O error and the caller must retry. Older binaries ignore the persisted
marker and lock entirely.
