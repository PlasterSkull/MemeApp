# Experimental deletion transport harness

This is not a registered RPC or production authentication implementation. The
harness maps fixed tokens to accounts and compares the requested replica key
against a key assembled from a trusted fixture server identity and authenticated
subject inside the same locked server operation as `DeleteV2`. It models both
MAUI formats (`127.0.0.1:35544/<userId>` and
`127.0.0.1:35545:<pin>/<userId>`), but does not prove that these strings form a
safe, unambiguous canonical protocol. It never parses the supplied key.

A real endpoint must define and validate a canonical authenticated server and
subject identity scheme, including how the server knows or verifies the client's
server/pin identity, then enforce that binding server-side with the mutation,
including session revocation/concurrency guarantees. A client preflight or a
caller-supplied server identity is not sufficient. No real adapter or endpoint
is provided; the experimental synchronizer cannot send deletions without an
explicit injected transport. Do not wire it to a real service until this design
is solved.

The replica's V2 lease serializes passes using the same `ReplicaStore` instance.
For different instances or processes using the same path, its exclusive lock
file fails immediately on contention rather than waiting or retrying. Callers
must schedule retries; cancellation does not turn that file-lock acquisition
into a cancellable wait. Local staging/edit operations are not serialized by
this lease and are reconciled by the replica's transactional state machine.
