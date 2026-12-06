# Design

## Context

The committed server store has owner/item keys and calls its owner trusted; this is not identity verification. Existing page structures and prototypes do not prove a safe exposed API. Main OpenSpec specs are empty. This is planning only under product STOP.

## Goals / Non-Goals

Define an independently testable private list boundary. Login, session implementation, public transport, individual read, media, UI, offline, writes, deployment and migration are excluded.

## Decisions

The following are revisable technical assumptions made under delegated planning authority, not explicit owner product decisions or evidence of current behavior:

- The protocol is a transport-neutral internal request/response, not a public HTTP/RPC selection. Request contains an optional opaque continuation only; page size is fixed at 100. Success contains `entries` of `{id: string, tags: string[]}` and nullable `continuation`; strings preserve stored canonical values, and owner, media and other fields are excluded. Failures are categorical `unauthenticated`, `invalid_continuation` or `unavailable`, with no metadata. A future adapter must map these without exposing sensitive data; it is not defined here. Request validation rejects unknown fields, including owner identifiers.
- Owner is a stable canonical server-side subject identifier from an independent trusted session verifier, never a request parameter. A and B have distinct subjects. A real verifier capable of authoritative admission and revoke ordering, canonicalization, and association between storage owners and subjects are necessary external dependencies; none is supplied or proven by a synthetic fixture. Session implementation remains outside this change.
- The verifier must make a fresh authoritative admission decision for each request. Confirmed revoke and admission are ordered by a shared authoritative linearization point: admission after revoke fails; admission before revoke may finish and deliver afterward. Expired, forged, missing or revoked sessions fail closed. No promise of immediate cancellation or multi-node consistency without proving this ordering. If the verifier cannot establish this property, do not expose the path.
- After admission, each request must complete a fresh owner-scoped store read for its requested page before success; the response data and continuation derive from that read, not cached metadata. A cache cannot substitute for that read or bypass fresh admission. If the read fails or cannot complete, return unavailable without partial or cached metadata; do not infer a store failure that the read did not detect. No cache technology is selected.
- Stable owner-local unique record ID defines ascending ordinal order; storage must provide a stable comparable canonical encoding. Continuation is opaque, integrity-protected, versioned and bound to the canonical subject and this fixed query, including last ID. It contains no plaintext metadata or secrets; protect confidentiality if subject or ID would otherwise be disclosed. Foreign, malformed, tampered, unsupported or unresolvable tokens fail without metadata. Key management, token lifespan and rotation remain implementation security prerequisites; inability to enforce integrity and owner binding blocks exposure.
- No snapshot guarantee: for a static library traversal returns every entry exactly once; concurrent changes may cause omissions or duplicates. Null continuation means no more entries observed for that traversal, not a durable snapshot. A fixed bound of 100 is a technical proposal, not a measured resource guarantee; individual record/tag size bounds and abuse protection require validation before exposure.

## Risks / Trade-offs

- Session verification, owner mapping, cache isolation, cursor key protection and ordering have not been proven; the real adapter and transport need dedicated end-to-end negative tests before exposure. In-memory fixtures do not prove real authentication.
- Existing paths may bypass this boundary; audit reachable reads separately before exposure.
- Revoke may not cancel already admitted work; distributed consistency cannot be assumed. The admission ordering is a dependency, not a claim about existing infrastructure.
- Responses and logs must not disclose credentials, session tokens or secrets. A successful response may include the opaque continuation; errors and logs must not disclose any continuation value or foreign metadata. Timing side channels are not assessed by this contract.
- Fixed page size does not bound payload bytes; production limits, abuse protection, and transport-specific mappings require separate review without weakening this contract.

## Migration Plan

No rollout or migration is authorized. A separate proposal must cover compatibility, rollout and rollback before exposure.

## Open Questions

No material protocol, pagination or in-flight semantics remain unspecified for this draft. Before production exposure, prove the actual verifier and cross-node ordering, choose secure token key lifecycle and payload-size limits, map errors at a separately reviewed transport, and audit bypasses. If these cannot satisfy the contract, revise and independently re-review; none implies permission to implement or lift STOP.
