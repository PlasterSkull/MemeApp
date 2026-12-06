# Tasks

These are future tasks only. Product STOP, independent review, readiness and a separate authorization apply before implementation or service execution.

## 1. Identity and boundary

- [ ] 1.1 Establish the canonical subject-to-owner mapping and trusted verifier interface; verify distinct synthetic subjects and rejection of missing, forged, expired and revoked sessions.
- [ ] 1.2 Depend on a real trusted verifier providing per-request authoritative admission and revoke ordering; session implementation is outside this change. Verify the boundary with deterministic fixture barriers for before/after revoke and unavailable verifier, including cached prior success; fixture results do not prove the real adapter.
- [ ] 1.3 Implement the transport-neutral request, response and fail-closed error categories; verify unknown fields including owner substitution are rejected and errors contain no metadata.

## 2. Owner-scoped traversal

- [ ] 2.1 Implement owner-filtered ID/tag reads with fixed page limit and stable ordinal ID ordering; verify two synthetic owners with overlapping tags, warmed cache isolation and empty library.
- [ ] 2.2 Implement versioned integrity-protected continuation bound to subject and fixed query; verify foreign, modified, malformed, unsupported and unresolvable tokens fail without metadata.
- [ ] 2.3 Verify traversal of an unchanged 201-record synthetic library yields ordered pages of at most 100 and every record once; document no snapshot guarantee for concurrent changes.
- [ ] 2.4 Verify every successful request completes a fresh owner-scoped page read and derives its response from that read; an injected failed or incomplete read, including with a warm cache, returns unavailable without partial or cached metadata. Verify responses and logs exclude credentials, session tokens and secrets; successful responses may contain opaque continuation, but errors and logs never contain continuation values or foreign metadata.

## 3. Integration and exposure prerequisites

- [ ] 3.1 Audit reachable read paths and verify none bypasses the intended boundary, recording scope and remaining paths.
- [ ] 3.2 Before exposure, establish and verify the actual trusted verifier and session adapter, canonical mapping, authoritative admission/revoke ordering across the actual deployment topology, and intended transport end to end with synthetic identities and negative cases. Missing or unproven dependencies block exposure; fixtures alone do not establish a real adapter or its ordering.
- [ ] 3.3 Document and security-review cursor key lifecycle, payload/abuse limits and transport error mapping; verify they preserve the contract before any exposure.
