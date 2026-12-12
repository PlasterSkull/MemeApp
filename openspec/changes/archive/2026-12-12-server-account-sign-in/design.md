# Design

## Context

Users owns account commands. Only a trusted server caller may supply the
session. ServerHost composes mail and cache, but does not publish the Users
backend or register account endpoints. Aspire supplies `ConnectionStrings:users`
and `ConnectionStrings:cache`; the Redis adapter requires TLS in Production.

## Goals / Non-Goals

Implement local registration and interactive sign-in. Do not introduce a
second auth store, a public API, real mail, client persistence, or logout.
Any future logout must affect only the current session.

## Decisions

- Store normalized login and email as unique lookup keys and a
  `PasswordHasher<DbMemeUser>` hash. Availability queries are advisory, not
  reservations. Keep unconfirmed accounts; a correct password can resume
  registration, but does not by itself authenticate a session.
- Use separate confirmation handlers for registration and sign-in. Both
  verify the code for the trusted session and their own purpose. Registration
  changes the email from unverified to verified; sign-in requires it to be
  verified already.
- Generate four random ASCII digits (leading zeroes allowed). Redis holds
  SHA-256 of the code under a per-issuance key with a ten-minute TTL.
  PostgreSQL binds the issuance to user, session digest and purpose, enforces
  expiry and counts five guesses. A wrong guess spends an attempt outside the
  transaction that rejects confirmation. Accepted reissuance replaces the
  prior challenge; a one-minute cooldown limits rapid reissuance.
- Use a conditional PostgreSQL delete, not Redis deletion, to consume the
  active issuance. Account checks/updates, successful consumption and nested
  Fusion sign-in use the Users operation transaction. Check the resulting
  session's user before completion. Use standard Fusion auth and replicated
  invalidation rather than separate grant/recovery tables.
- `IMailSender` accepts the typed recipient and code. Its current adapter
  neither sends nor displays them. An awaiting-confirmation status describes
  the next step, not successful delivery. Infrastructure failures are not
  account-status results.

## Risks / Trade-offs

- Neither five guesses nor the cooldown provides cross-session abuse control.
  A Redis snapshot permits offline enumeration of the short code. Protection
  of that snapshot is deferred, not a property of the MVP.
- Diagnostic masking is separate from persistence. Fusion's standard
  MessagePack operation payload can contain a confirmation code and live
  session identifier. Treat logs of operations and their backups like the
  sessions table; do not export them as diagnostics. Revisit access, retention
  and whether to omit or protect those values before exposure.
- A lost response after a possible commit is not evidence that sign-in failed.
  If the result cannot be established, require fresh interactive sign-in rather
  than replay; safe cleanup without affecting other devices remains open.
- Before exposure, verify transaction rollback, concurrency, cross-host
  invalidation, DI and the trusted session boundary with the real providers.
  Mail failure/reissue, distributed limits, rehash and expired-row cleanup
  remain follow-ups; there is no cross-store transaction or delivery guarantee.
