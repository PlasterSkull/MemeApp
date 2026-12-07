# Import intent journal

Run with `dotnet run --project test-impl/import-journal/MemeApp.ImportJournal.Smoke`.
The test uses synthetic bytes in a fresh temporary directory and leaves its artifacts
there for inspection.
Run `dotnet run --project tests/MemeApp.ImportJournal.UiSmoke` for an isolated
server-side render of the same journal status component used by the Windows UI.
It checks completed, recoverable and incomplete wording and recovery-button visibility;
it does not launch the native application or exercise the clipboard.

The mobile prototype uses the journal for file and clipboard imports. An integration must call
`Begin` and await its success **before opening or reading** the source, then stage
the stream with an application-selected `maxBytes` limit. Oversized streams retain at
most that many bytes as an incomplete artifact. On restart, inspect every entry, including malformed intents and partial
content, and offer an explicit recovery path. An intent without complete content
cannot recreate ephemeral clipboard/file data. A staged marker means the copy
completed, not that the media or subsequent library import is valid or committed.
Consumers must validate content and make final import idempotent. There is deliberately
no cleanup or automatic retry; never delete orphan artifacts as part of recovery.

The prototype sets an aggregate limit of 1,000,000,000 bytes per account journal,
counting both complete and partial `content.stage` files, in addition to the per-file
limit. Copies are retained even on failure; there is no automatic cleanup. Stage
operations for the same journal are serialized within one process, not across
processes. The journal requires a single owning application; multiple processes
must not write to it concurrently. The limit covers staged content, not all disk
usage (for example, replica media and metadata are separate).

Windows bitmap imports write a provisional intent before opening the bitmap, then
persist its observed type and matching name once before staging. Missing, invalid,
or incomplete type metadata cannot be recovered. The smoke tests use synthetic
streams and do not read the user's clipboard. Actual Windows and Android clipboard
behavior on a device has not been tested.

The directory is private application storage and should have suitable OS access
controls. Metadata may contain sensitive information. The API assumes a single owner
per intent and does not provide cross-process coordination, integrity checks, a
completion protocol, or protection against hostile filesystem modifications.
`Flush(true)` requests file data synchronization, but directory entries are not
fsynced and hardware/filesystem behavior varies. Abrupt power loss may lose or reorder
files or markers even after methods return; this is not a power-loss transaction.
