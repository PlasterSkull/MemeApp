# Experimental V2 tag-write completion: partial implementation

The staged outbox is not connected to a transport and must not be used for
production writes. The internal durable server method records a `deleted`
outcome. The replica can record a validated immutable receipt and apply
non-superseded outcomes transactionally; there is no transport adapter yet.
The existing public V2 server method still throws for an initial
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

## Experimental client transaction

The receipt primitive records a validated result in durable immutable history,
keyed by operation ID, without changing the active outbox row. A separate
application stage reconciles a non-superseded result transactionally. A byte- or
semantic-identical duplicate is a no-op; a different result for the same ID is
an error. Never remove the operation before history is committed. A `deleted`
result is a terminal outcome for the request, **not** permission to discard
local work: persist the deletion observation and submitted/base/current local
tags for explicit reconciliation. Retain the tombstone and all conflicts.

For live outcomes, compare the response against the latest durable observed
revision and tombstone inside that transaction. Never roll back an observation
or resurrect an item. Reconcile subsequent local edits against the submitted
value, preserving an explicit conflict if reconciliation is ambiguous. A stale
response is recorded but not applied when a newer observation or tombstone is
present: the application returns `blocked` and retains pending, receipt and
local edits for explicit reconciliation. The reconciliation stage can
inspect and durably checkpoint the item, observation, tombstone, pending,
receipts, conflicts and active delete using a whole-snapshot CAS. Reusing the
checkpoint ID with identical evidence is idempotent; changed evidence is
rejected. Capturing evidence does not make or apply a reconciliation decision.
For a blocked receipt with a newer live observation, a separate internal
manual decision records the user's chosen tags and applies them only after a
transactional recheck. Old local values, observed values and receipt remain
in the checkpoint and history. The pending operation and marker are deliberately
retained, not physically deleted; retransmission and ordinary receipt
application are blocked after a manual choice. An outbox-retirement stage and
subsequent publication of the chosen value are not implemented. A tombstone
fails closed; no restore or deletion is inferred.
Deleted results retain local edits and install the tombstone. V2 conflict
resolution requires the caller's expected local tags and rejects a newer
observation.

Checkpoints include the immutable account and a randomly generated, persisted
per-database replica ID; another account or independently created replica
cannot replay them. A byte-for-byte database copy retains the same identity:
cloning a database is not independent replica provisioning. Legacy checkpoints
without identity are retained as historical evidence but cannot be replayed as
bound checkpoints. No implicit rebinding or history rewrite occurs.

New checkpoints also carry a durable database-wide mutation version maintained
by triggers on replica state tables, detecting tracked ABA changes; this is
conservative and unrelated changes may invalidate a decision. Older checkpoints
without a version remain evidence but cannot authorize a manual choice. A
retry of an identity-bearing pre-version checkpoint compares the old evidence
semantically without rewriting it; a different snapshot is still rejected.
Such a retry does not upgrade the checkpoint's authority. A
successful duplicate only proves the same evidence or decision was durably
captured, **not** that it is still fresh. Snapshot metadata is not an exhaustive
representation of all replica or server state. Manual application revalidates
identity, version and relevant current state in its mutation transaction. Future
decision types must perform their own equivalent validation and must not rely
on a checkpoint alone as authorization or freshness proof.

Serialize preparation, network passes, snapshot transitions and result
application with the existing protocol lease; transactions and uniqueness
constraints remain necessary for crash and duplicate safety. Test crash
boundaries, retries, delete-before-send, applied-before-delete, newer snapshots,
concurrent edits, cross-process races and mismatched identities before wiring
the implementation. Existing pending V1 operations must be completed using V1
before activation; changing their fingerprint to V2 is not a migration.
