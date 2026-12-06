# Proposal

## Why

The agreed MVP has separate personal libraries for multiple accounts. A narrow, reviewable server-side metadata-read boundary is needed before claiming isolation; this is a planning hypothesis, not proof of a secure implementation.

## What Changes

- Propose listing only the authenticated owner's record identifiers and tags, without media or individual-record reads.
- Specify fail-closed behavior and synthetic isolation checks at a trusted identity boundary. The owner-scoped principal and fail-closed model are revisable technical hypotheses accepted for planning by the coordinator, not user decisions.
- Define a bounded, cursor-paginated internal service contract and explicit session-admission semantics as revisable technical assumptions delegated for this draft. This is not a choice of public HTTP/RPC protocol or an owner-approved product decision.

## Capabilities

### New Capabilities

- `server/private-metadata-read`: private owner-scoped listing of record identifiers and tags.

### Modified Capabilities

None: the current OpenSpec inventory contains no main capabilities.

## Impact

Server metadata storage and its future trusted identity adapter are affected; no transport or authentication implementation is asserted. `LibraryStore` already describes its owner parameter as trusted and stores owner/item keys; this does not establish a safe public boundary. This change excludes writes, media, UI, offline and synchronization, deployment and implementation. Product development remains under STOP; review of this proposal does not lift it. A public adapter and its security evidence are separate prerequisites for exposure.
