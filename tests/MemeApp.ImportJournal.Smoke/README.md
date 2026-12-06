# Import intent journal

Run with `dotnet run --project tests/MemeApp.ImportJournal.Smoke`.
The test uses synthetic bytes in a fresh temporary directory and leaves its artifacts
there for inspection.

The primitive is not wired into the UI or import pipeline. An integration must call
`Begin` and await its success **before opening or reading** the source, then stage
the stream with an application-selected `maxBytes` limit. Oversized streams retain at
most that many bytes as an incomplete artifact. On restart, inspect every entry, including malformed intents and partial
content, and offer an explicit recovery path. An intent without complete content
cannot recreate ephemeral clipboard/file data. A staged marker means the copy
completed, not that the media or subsequent library import is valid or committed.
Consumers must validate content and make final import idempotent. There is deliberately
no cleanup or automatic retry; never delete orphan artifacts as part of recovery.

The directory is private application storage and should have suitable OS access
controls. Metadata may contain sensitive information. The API assumes a single owner
per intent and does not provide cross-process coordination, integrity checks, a
completion protocol, or protection against hostile filesystem modifications.
`Flush(true)` requests file data synchronization, but directory entries are not
fsynced and hardware/filesystem behavior varies. Abrupt power loss may lose or reorder
files or markers even after methods return; this is not a power-loss transaction.
