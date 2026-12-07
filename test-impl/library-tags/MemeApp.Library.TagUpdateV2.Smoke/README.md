# Experimental V2 tag updates

Run `dotnet run --project test-impl/library-tags/MemeApp.Library.TagUpdateV2.Smoke`.
The harness uses a fresh SQLite database and independent connections for the race.

`UpdateTagsV2` is storage-only, not an RPC or DI registration. Its owner must be
derived from authentication. Legacy operations remain gated after any tombstone;
V2 only permits updates to live targets. Successful and conflicting retries are
durable even after a later deletion. New operations against a deleted target fail.
Operation IDs share an owner-scoped namespace with creates, legacy updates,
attachments and deletions; V1 and V2 update fingerprints intentionally differ.
No tombstone or media is physically removed. Before exposing this experimentally,
clients need deletion-aware sync, explicit error mapping, and a compatible
capability/version negotiation; the V1 conflict listing remains gated.
