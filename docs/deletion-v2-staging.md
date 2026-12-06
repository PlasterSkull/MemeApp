# Local library deletion V2: staging

This stage adds the V1 capability gate and a read-only, owner-scoped V2
tombstone page. It does **not** enable deletion, create tombstones, update
replicas, or remove media. The tombstone page alone is not a complete V2 sync
protocol: live-item paging and snapshot coordination remain to be designed.

An owner with any tombstone cannot use the V1 library reads or writes,
including retries of operations that previously succeeded. Other owners are
unaffected. Authentication and direct media transfer are not library sync.

Do not introduce a tombstone writer yet. The gate currently checks before
the V1 operation rather than in the same SQLite transaction. A writer must
first make gate checks and V1 reads/writes atomic against deletion across
connections and processes, and increment the owner version in the same
transaction as the tombstone. It must also implement durable operation-id
deduplication and delete/edit conflicts. Tests must cover those races and
restarts before any deletion RPC or UI is enabled. Older server binaries
without this gate must not access the same database after enabling deletion.
