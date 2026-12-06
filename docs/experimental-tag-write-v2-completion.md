# Experimental V2 tag-write completion: partial implementation

The staged outbox is not connected to a transport and must not be used for
production writes. The internal durable server method records a `deleted`
outcome. The replica can now record a validated immutable receipt without
removing pending or applying state; it has no state-application path or
transport adapter yet. The existing public V2 server method still throws for an initial
write to a deleted item. A generic exception is not evidence that it is safe to
discard an uncertain operation.

## Internal server transaction

Use an internal typed result with operation ID, item ID, base revision, the
canonical submitted base and local tags, and one of `applied`, `conflict`, or
`deleted`. The deleted result includes the tombstone revision and no live tags.
The authenticated owner is supplied by the transport, never chosen by the
request body. A client validates the identity and exact canonical base/local
against its durable operation before processing any result.

In the same database transaction, first look up the owner/operation ID in the
shared operation namespace and enforce the existing V2 fingerprint. Return
the exact stored result on a matching retry, including when a later tombstone
exists. For a first attempt against a tombstone, persist the typed `deleted`
result and its fingerprint before returning. The normal live update and its
result are likewise committed together. A lost response then always has the
same durable answer. A reused ID with different content or another operation
kind must remain an error. Verify that the requested base revision belongs to
the item before recording an outcome; malformed and unauthorized requests
must not gain a durable success-like result.

For a dirty item with a newer live observation, staging retains the original
base revision and local value and leaves the observation untouched. The server
merges against its actual current revision or reports a conflict. An observed
tombstone blocks a new operation. Recording the result still does not apply
it: a later client transaction must reconcile the receipt, later edits and the
latest observation without rolling any of them back.

An applied receipt is checked against the server's three-way merge, including
the stored spelling on a set-equal no-op, before insertion. Existing immutable
server results or replica receipts written by earlier experimental builds are
not rewritten; a historically incorrect result may be rejected and require
explicit investigation rather than automatic repair.
Conflict receipts additionally require a revision newer than the base and one
of the server's conflict predicates: an ambiguous rename or a merge exceeding
the tag limit. Invalid responses do not consume the pending operation.

## Proposed client transaction

The receipt primitive records a validated result in durable immutable history,
keyed by operation ID, without changing the active outbox row. The subsequent
application stage must reconcile that row transactionally. A byte- or
semantic-identical duplicate is a no-op; a different result for the same ID is
an error. Never remove the operation before history is committed. A `deleted`
result is a terminal outcome for the request, **not** permission to discard
local work: persist the deletion observation and submitted/base/current local
tags for explicit reconciliation. Retain the tombstone and all conflicts.

For live outcomes, compare the response against the latest durable observed
revision and tombstone inside that transaction. Never roll back an observation
or resurrect an item. Reconcile subsequent local edits against the submitted
value, preserving an explicit conflict if reconciliation is ambiguous. A stale
response must still be recorded as the outcome of its operation but must not
replace a newer observation. A matching tombstone at a newer revision blocks
normal live installation and requires explicit reconciliation.

Serialize preparation, network passes, snapshot transitions and result
application with the existing protocol lease; transactions and uniqueness
constraints remain necessary for crash and duplicate safety. Test crash
boundaries, retries, delete-before-send, applied-before-delete, newer snapshots,
concurrent edits, cross-process races and mismatched identities before wiring
the implementation. Existing pending V1 operations must be completed using V1
before activation; changing their fingerprint to V2 is not a migration.
