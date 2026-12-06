# Staged V2 metadata harness

Run `dotnet run --project tests/MemeApp.V2Harness/MemeApp.V2Harness.csproj`.
An exception or nonzero exit indicates failure. Each run creates uniquely named,
isolated SQLite databases under the system temporary directory and prints their
location. It deliberately does not delete them or touch application data.

The harness calls the actual server and replica stores in one process. Its
metadata-only adapter scans paginated V2 server snapshots, installs them on
two replicas and forwards deletion requests/results. It exercises retries after
a lost response and restart, a delayed live conflict arriving after a newer
tombstone, offline edits, owner isolation, and the V1 compatibility gates.
`allowUnsyncedWork` is explicitly enabled where necessary to model the staged
reconciliation path; this is not an application activation policy.

This is not a public RPC, UI, authentication, real transport, concurrency,
media/cache, or file-deletion test. It does not exercise the staged downloader's
JSON validation, version-change retry or media handling, and it does not
implement resolution of delete conflicts or unsynced edits.
