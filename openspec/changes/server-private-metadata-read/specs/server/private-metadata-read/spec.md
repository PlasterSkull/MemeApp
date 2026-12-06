# Spec Delta

## Purpose

Define a private server-side metadata listing boundary for separate personal meme libraries.

## ADDED Requirements

### Requirement: Owner-scoped metadata
The listing SHALL return only record identifiers and tags belonging to the owner identified by a verified server-side principal, and no media or other metadata.

#### Scenario: Two distinct owners with overlapping tags
- **GIVEN** owners A and B have distinct canonical identities and each has a record tagged `shared`
- **WHEN** a request with A's verified principal lists metadata
- **THEN** its returned records contain only A's identifiers and tags, never B's records

#### Scenario: Other owner and warmed cache
- **GIVEN** a successful listing for A has warmed any applicable cache and B has a different library
- **WHEN** a request with B's verified principal lists metadata
- **THEN** its returned records contain only B's identifiers and tags, never A's records

#### Scenario: Client attempts owner substitution
- **GIVEN** a request uses A's verified principal and supplies or attempts to supply B's owner identifier
- **WHEN** the server processes the request
- **THEN** it rejects the request without returning metadata

### Requirement: Fail closed on identity failure
The listing SHALL fail without returning metadata when the verified principal is absent, invalid, or cannot be established.

#### Scenario: Missing identity
- **WHEN** a request has no verified principal
- **THEN** it fails without a metadata result

#### Scenario: Verification error
- **WHEN** identity verification fails or the verifying component is unavailable
- **THEN** the request fails without a metadata result, including any previously cached result

### Requirement: Read failure is not an empty library
After admission, each request SHALL complete a fresh owner-scoped store read for the requested page before success. Returned entries and continuation SHALL derive from that read, not cached metadata. If the read fails or cannot complete, the listing SHALL return failure, not a successful empty result, partial result or cached result.

#### Scenario: Store failure
- **WHEN** the store fails during a request with a verified principal
- **THEN** the request fails without returning a partial or cached metadata result

#### Scenario: Warm cache and unavailable store
- **GIVEN** a prior successful page is cached and the store cannot complete the current page read
- **WHEN** an admitted owner requests that page
- **THEN** the request fails unavailable without returning cached or partial metadata

#### Scenario: Successfully read empty library
- **GIVEN** a verified principal whose library is empty
- **WHEN** the store completes the read successfully
- **THEN** the result is successful and contains no records

### Requirement: Bounded deterministic traversal
The internal request SHALL accept only an optional opaque continuation and reject unknown fields. A successful response SHALL contain at most 100 entries of string ID and string-array tags and a nullable continuation, with no other record fields. The server SHALL enumerate by stable, unique owner-local ID in ascending ordinal order.

#### Scenario: Static library across pages
- **GIVEN** a verified owner has 201 unchanged records
- **WHEN** the owner follows each returned continuation until null
- **THEN** the pages have at most 100 entries and contain all 201 records exactly once in ID order

### Requirement: Traversal consistency
For an unchanged library, following continuations SHALL return every record exactly once and terminate with null continuation. Concurrent changes need not yield a snapshot and can cause omissions or duplicates.

#### Scenario: Concurrent change
- **GIVEN** records are changed while an owner traverses pages
- **WHEN** the owner follows continuations
- **THEN** the traversal makes no snapshot or completeness guarantee

#### Scenario: Empty library
- **WHEN** an authenticated owner with no records lists the first page
- **THEN** success contains an empty entries array and null continuation

### Requirement: Continuation isolation
The server SHALL verify integrity, format version, canonical owner and fixed-query binding of each continuation before using it. It SHALL reject malformed, modified, unsupported, foreign or unresolvable continuations without returning metadata. Tokens SHALL not disclose plaintext metadata or secrets.

#### Scenario: Foreign or tampered continuation
- **GIVEN** A has a continuation and B has a different verified subject
- **WHEN** B submits A's continuation or A submits a modified continuation
- **THEN** the request fails as invalid continuation without metadata

### Requirement: Per-request admission and revocation
Each request SHALL be admitted only after a fresh authoritative session verification; the verifier SHALL order each admission and confirmed revoke at a shared authoritative linearization point. A request admitted before confirmed revoke MAY complete afterward, while an admission ordered after confirmed revoke SHALL fail without metadata.

#### Scenario: Revoke race
- **GIVEN** one request is admitted before confirmed revoke and another is checked after confirmed revoke
- **WHEN** both requests proceed
- **THEN** the first may complete and the second fails without metadata

### Requirement: Verification and cache failures
Expired, forged, missing or revoked sessions and unavailable verification SHALL fail closed. Cached results SHALL never bypass admission or replace the required current store read.

#### Scenario: Session invalid or verifier unavailable
- **WHEN** the session is forged, expired or revoked, or the verifier is unavailable
- **THEN** the request fails without metadata even if a prior result is cached

### Requirement: Failure and sensitive data
The internal boundary SHALL distinguish unauthenticated, invalid-continuation and unavailable failures from successful empty pages without including metadata in failures. Responses and logs SHALL NOT include credentials, session tokens or secrets. Success MAY include the opaque continuation; errors and logs SHALL NOT include continuation values or another owner's metadata.

#### Scenario: Continuation in a successful response
- **WHEN** a successful page has more records to traverse
- **THEN** the response may contain its opaque continuation but no credentials or session tokens

#### Scenario: Continuation is not disclosed on failure or in logs
- **WHEN** a request with a continuation fails or is logged
- **THEN** neither the error response nor logs contain the continuation value, credentials or session tokens

#### Scenario: Store failure after earlier success
- **GIVEN** an earlier successful result was cached
- **WHEN** the current store read fails
- **THEN** the response is unavailable without partial or cached metadata and logs contain no sensitive data
