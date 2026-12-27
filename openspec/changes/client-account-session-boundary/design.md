# Design

## Context

The existing UI.Core forms invoke nullable direct `Func<..., Task>` delegates;
completion does not say whether a challenge was accepted. Users commands are
registered as Fusion `RpcServiceMode.Local` and require a trusted `Session`.
That registration alone does not establish that no other adapter or route can
reach the commands; a complete exposure inventory remains a gate.
The current ServerHost `Program.cs` selects `ServerInfrastructureModule` or
`ServerStorageInfrastructureModule`, neither of which declares `UsersModule`.
Separately, the repository contains a `ServerRootModule` that depends on
`UsersModule`; `UsersModule` includes `MemeUserSettingsModule`, whose Fusion
registration uses `AddServer`. The inspected Program does not select that root.
This static observation neither proves all compositions safe nor authorizes
enabling that root; inventory every actual entry point before exposure.
Sign-up returns `AwaitingConfirmation`, `LoginOrEmailUnavailable` or
`TryAgainLater`; sign-in returns `InvalidCredentials`,
`AwaitingSignInConfirmation`, `AwaitingSignUpConfirmation` or `TryAgainLater`.
The latter distinction determines which internal confirmation handler runs.
Awaiting does not prove email delivery; the configured sender is a stub.

The limited initial apply added an unused internal `AccountInteractionOutcome`
enum. The later closed client flow consumes it through host-supplied callbacks
and requires it to be public as a component parameter type; this does not make
it an approved wire protocol or implement trusted attempt binding.

The owner subsequently authorized incremental development in a closed dev
environment without requiring every public-deployment gate before each step.
The client-only step composes the existing forms with explicit,
host-supplied outcome callbacks. It adds no route or backend registration;
an unknown or out-of-stage result blocks the local flow, but a remount loses
that state. This is not a trusted recovery boundary or working authentication.
Actual integration, sensitive journal handling and public-deployment gates
remain open and are not represented as satisfied by the closed dev step.

A subsequent closed-dev step adds a non-routable `AccountUsersHost` and
`AccountUsersAdapter` to ServerHost. The adapter uses the existing Fusion
commander, requires an initialized scoped session resolver, preserves
registration-versus-sign-in confirmation purpose and checks Fusion `IAuth`
after a completed confirmation. At that step it was not mounted or routed;
later an opt-in local ServerHost composition mounted it on a local route.
`IAuth` is a computed service, so this observation is not
proof of authoritative freshness or security. The adapter has no resend
operation, no durable recovery or 30/90 enforcement; the mail sender is
still a stub in the normal composition. A later isolated manual run exercised
selected Users/Fusion paths, not the remaining security and lifecycle gates.
The owner's choice is immediate sign-in following successful registration
confirmation, with no second password or code, and session retention subject
to the selected policy. The local host observes the scoped session using
Fusion's `ComputedStateComponent` and `IAuth.GetAuthInfo`, so Fusion
invalidation can refresh the presentation without remounting. A positive
observation shows the current account identifier and explicitly does not
confirm a different attempt or account switch; a start operation can also
report an existing session without claiming the attempted credentials
succeeded. Errors do not become success. The form and adapter are recreated
when signed-in state transitions back to anonymous. Cached `IAuth` and
invalidation are not proof of authoritative freshness, race-free authorization,
cross-process revocation or correct policy enforcement.

The owner selected one preconfigured fixed code for the explicitly enabled
local Development composition. Users normally registers a random generator;
only the local module replaces it with a generator whose value comes from the
required `MEMEAPP_DEV_CONFIRMATION_CODE` process environment variable. The
bootstrap also requires `MEMEAPP_LOCAL_ACCOUNT_MODE=1` and an explicitly
Development process environment, and rejects a conflicting environment.
The code is not committed or displayed by the application; the developer
supplies and retains it. It is not secret authentication, production security,
or safe for actual users. It must remain stable across local host restarts if
pending local challenges are to be completed.

The former local mailbox and its message-revision/readiness machinery have
been removed from the current composition; the normal no-delivery mail stub
and its original contract are reused. The local recovery path reads unexpired
pending rows for the scoped session; when multiple synthetic challenges exist,
the user selects the purpose and address and the choice is rechecked before
it is restored. A newly initiated operation uses the purpose returned by
Users. An in-memory suppression prevents the same observed challenge from being restored
while a confirmation result is indeterminate; only a definite rejection
releases its own in-flight lease. Local sign-out separately retires all
observed pending challenges, so an earlier rejection cannot undo retirement.
This is intentionally not durable recovery fencing: server restart loses the
local tracker, the pending lookup is not atomic with the unchanged Users
confirmation command, cache or mail failures can leave a pending row without
a usable verifier, and cross-process and replacement races remain open.

For the closed dev flow, a `ConfirmationCodeRejectedException` distinguishes
one narrow mismatch path: the independent failed-attempt decrement completed
on an active challenge with more than one attempt at that update. A separate
`ConfirmationAttemptsExhaustedException` identifies an update from one
remaining attempt to zero. Both derive from the existing
`InvalidOperationException` type to preserve command and service signatures.
The adapter maps the first to `Rejected` and the second to `AttemptsExhausted`;
all other exceptions and uncertain outcomes remain unknown. If neither
conditional update affects a row, the result is unknown. These independent
statements do not prove that no concurrent operation authenticated the
session, that attempts remain by the time the result arrives, or that the
challenge has not since been replaced. Exhaustion stops this component
instance and explains that a new sign-in and code are required; the actual
safe recovery mechanism is not yet implemented. No exception text is used
for classification.

The centrally pinned Fusion 16.2.45 tag resolves to source commit
`ee2af59fc5a09473bbedf244d53e36e46f5ae8c9` in the local official checkout.
At that commit `SessionMiddleware` reads a session cookie and sets the scoped
resolver, creates a new session if necessary, and optionally consults an
`ISessionValidator`. On invalid validation or a non-cancellation exception it
creates a fresh session and uses its invalid-session handler; the default
handler redirects, and a reload guard can continue with the fresh session.
Protected work must not interpret that replacement as authenticated or as
successful recovery. The middleware can log a `Session`; at this commit
`Session.ToString()` returns its full ID when sanitization is inactive.
Its defaults include a 28-day cookie and cookie renewal,
not the owner's server-enforced 30/90 policy. `SessionInfo` includes CreatedAt
and LastSeenAt but their presence does not establish correct enforcement.
Fusion's `AuthEndpoints.SignOut` signs out an ASP.NET authentication scheme;
it is not evidence that the desired Fusion session and races are revoked.
None of these primitives alone proves a trusted boundary.

Read-only inspection at that commit: Fusion's `DbOperationScope<TDbContext>`
rejects a different scope type or shard and enrolls contexts in its master
connection and transaction. Its outermost provider commits or disposes and
rolls back; retry and in-doubt commit verification can persist operation or
event data. `DbAuthService.Backend.SignIn` resolves a shard and requests an
operation context. Current Users confirmation performs an independent
preliminary read, then uses a `UsersDbContext` operation context, locks or
updates the account first, consumes the challenge, gets the session and calls
nested `AuthBackend_SignIn`. Issuance separately commits before cache/mail.
`ChallengeId` is a concurrency token in a challenge keyed by session digest
and purpose; confirmation deletes the challenge, so it is not a durable
recovery record. Memes uses a distinct `MemesDbContext`. These observations
suggest a possible Users-only path, not demonstrated shared transaction,
shard, lock order, rollback, nested retry or journal safety.

## Goals / Non-Goals

**Goals:** Define a reviewable outcome model and fail-closed Web boundary,
including race-safe recovery and authoritative session limits.

**Non-Goals:** Implement a public endpoint, select the native handoff, claim
delivery, perform a security assessment, or resolve production storage and
deployment. The closed dev flow does not itself authorize public exposure.

## Decisions

1. **Outcome contract, not callback completion.** A future client-facing
   adapter returns a closed tagged result: `AwaitingCode` (opaque attempt
   state owned by the trusted boundary, no delivery claim), `Rejected`,
   `RetryLater`, `Confirmed`, `AttemptsExhausted`, or `Unknown`. Confirmation purpose remains
   server-side and is never selected by a caller-provided enum. `Confirmed`
   requires a verified committed operation and authoritative current-session
   observation; a mere successful transport or local callback is not enough.
   The future adapter must validate both the numeric value and the operation
   stage, map invalid, missing, out-of-stage or unknown tags and interrupted
   requests to `Unknown`, and bind each result to the matching trusted attempt.
   The closed client flow rejects unknown numeric values and outcomes not
   expected for the confirmation stage; the enum alone does not. It does not
   verify a trusted attempt, survive remount, or validate the host's assertion.
   The closed-dev adapter's `Confirmed` is based on a completed command and
   Fusion `IAuth` observation; it must not be interpreted as satisfying the
   trusted authoritative-confirmation requirement above.
   Payloads contain no password, code, session identifier or exception text.
   Error text, enumeration resistance and rate-limit disclosure require review.
   Alternative: expose internal enums directly; rejected because they are
   local-only and expose internal purpose/status details before review.

2. **Server-selected Web session.** A reviewed adapter resolves the session
   from the authenticated request/circuit context and constructs local Users
   commands on the server. It must not accept a session ID in client arguments,
   even if the request also has a cookie. A cookie/session resolver is a
   candidate, not an already-secure solution: prove scoped binding across
   HTTP, interactive circuit and reconnect, cookie integrity and deployment
   controls, fixation resistance, CSRF/origin protection, and authorization
   for each operation. Independently validate the original bound identity,
   authorization, revocation and expiry at the trusted operation boundary,
   including every circuit invocation and reconnect; a validator failure,
   exception, fresh replacement, stale cache or unavailable authority cannot
   authorize work. Bind a circuit to a versioned server-side session context;
   reconnect must rebind and revalidate, never inherit an authorization
   decision. Read-only and mutating protected operations both check authority;
   sensitive commits additionally enforce the ordering in decision 4.
   Explicitly guard credentials before interactivity.
   Inventory all HTTP, RPC, hub, command and proxy adapters and inherited
   framework registrations, not just the Users service registration.
   Alternative: exposing Fusion backend commands or letting the client choose
   a `Session`; rejected as an untrusted confused-deputy boundary.

3. **Unknown confirmation is a fenced recovery.** Locally stop submission of
   the old code immediately and do not display a signed-in state. The server
   must durably retire/fence that attempt and revoke or isolate its possible
   session before issuing a fresh session context. Confirmation commit and
   retirement need an atomic ordering or equivalent fencing checked at commit:
   a delayed confirmation cannot sign in after retirement. Then require a new
   password-based interactive sign-in and new issuance/code; do not silently
   reauthenticate or invalidate other devices. If identity of the uncertain
   attempt, ordering, revocation or response is uncertain, remain blocked and
   retry only a reviewed idempotent recovery operation; do not treat cookie
   deletion or a sign-out request alone as proof. Exact persistence,
   reconciliation and races remain security-review blockers. Proposed durable
   model: before any issuance or confirmation side effect, persist a server-
   allocated attempt record linked to the bound session generation, purpose,
   challenge generation and operation state. Lookup and recovery derive that
   record from the trusted bound context; an opaque client correlation value,
   if used, is not a bearer credential and cannot select a foreign session.
   A missing or ambiguous record is not an implicit success.

   Confirmation and retirement serialize on that record and session generation
   in the same durable transaction as the authentication commit. If confirmation
   commits first, retirement revokes that exact session generation; if retirement
   commits first, a conditional confirmation commit fails. Recovery records a
   durable, idempotent result, and a lost recovery response is reconciled
   against that record before a replacement context is used. Retain tombstones
   long enough to outlive in-flight work and replay windows; concrete retention
   and safe storage are review gates. If current Fusion/Users transaction
   boundaries cannot provide this ordering, do not claim fencing or expose the
   flow. A crash before commit rolls back; a crash after commit is reconciled
   from durable state. Unavailable or inconsistent state blocks recovery.

   Proposed lock order for existing-account flows: account row, then
   attempt/challenge rows in deterministic key order, then session generation.
   Initial registration and paths without an account need a separately
   reviewed compatible order. The preliminary read is only a hint: revalidate
   ownership, generation, purpose and state under the locks. Avoid a recovery
   path that locks the generation first and later requests the account lock.
   Attempt, retirement and nested sign-in must actually participate in one
   `UsersDbContext` operation scope and shard, or an independently reviewed
   equivalent; prove enlistment, rollback, nested retries and in-doubt commit
   behavior. Calling Commander within a handler does not itself prove that
   condition. Fusion operation/event journal paths need secret review.

   Locate the prior generation only through a still-valid server-bound context
   whose association with the durable attempt was established before issuance;
   the client cannot select an arbitrary session or attempt. A changed cookie,
   lost circuit binding or missing/ambiguous record is not proof of that
   association. No safe cross-cookie recovery selector is selected: remain
   blocked if the old binding cannot be proven, including after middleware
   creates a fresh session. An alternative needs separately reviewed binding,
   not an opaque bearer selector. Tombstones persist until delayed commands,
   retries, commit verification and reconnections are provably unable to
   refer to them; no finite duration is approved until those bounds and
   crash/failover behavior are demonstrated. Without a safe bound, do not
   garbage-collect them or enable the feature.

   Start/issuance also needs an operation identity persisted before side
   effects: a lost response requires reconciliation of the same attempt when
   possible, not blind reissuance or a delivery claim. If reconciliation is
   impossible, the attempt remains blocked pending proven retirement. Persist
   no raw password or code in that record.
   Current sign-in can replace a same-purpose challenge for the same user or
   session; another device's new challenge can therefore invalidate this one.
   A replaced, stale, expired or uncertain challenge returns a generic safe
   outcome and never authorizes or asserts which other device acted. Map the
   two internal confirmation purposes server-side; do not silently try both.
   Delivery and partial failure after a committed challenge remain unknown
   until a reviewed reconciliation design handles them. If mail dispatch
   cannot be reconciled, remain unresolved without claiming delivery; before
   any new issuance, idempotently retire the original attempt and prove
   retirement under the same fencing rules. Do not retain a password or code
   merely to make replay possible.

4. **Authoritative time and revocation.** Enforce inactivity from the last
   qualifying server activity and a fixed absolute deadline from authenticated
   session creation, on the trusted side for every protected operation;
   never extend the absolute deadline. Define qualifying activity, clock,
   clock-skew policy, renew threshold and cross-host consistency before
   implementation. The delegated working decision is to read PostgreSQL
   `clock_timestamp()` as `t` after acquiring the agreed locks, including the
   session-generation serialization lock. For an existing authenticated
   generation, deny if state or clock is invalid, unavailable, indeterminate
   or regresses, or if `t >= min(lastActivity + 30 days, authOrigin + 90 days)`.
   Set both immutable `authOrigin` and initial `lastActivity` for a new
   authenticated generation to `t` at its last check before successful commit;
   this is not the exact commit time and can precede it substantially.
   Update `lastActivity` only within a successfully committed transaction for
   a qualifying user-initiated protected operation; polling, reconnect,
   failures and renewal alone do not count. An uncertain commit is reconciled
   against durable state and never assumed successful. No grace period extends
   either deadline. Clock health and database failover semantics must be
   checked; persisted activity never moves backward and ambiguous or backward
   time fails closed.
   Expired, revoked, unavailable or indeterminate state fails
   closed. Renewal must not resurrect a revoked/expired session. Ordinary
   sign-out revokes only the currently bound device session and clears relevant
   client state; a lost response is not proof of revocation. A protected
   mutation, renewal, expiry and revoke share a durable session-generation
   check and serialization point: if revoke wins before the checked mutation,
   the later mutation cannot commit; if a mutation commits first, revocation
   blocks later commits. The working deadline rule checks current trusted
   time after locks immediately before authorizing the final durable mutation:
   if at or past a deadline, deny; a transaction admitted before the deadline
   can commit after it because this check is not a commit timestamp. Strict
   commit-before-deadline cannot be claimed from such a check alone; operations
   requiring that guarantee remain closed until demonstrated. The pre-commit
   origin is conservative and may substantially precede commit; the delegated
   decision does not claim exact commit-time enforcement.
   For external effects that cannot share that transaction, a reviewed
   downstream fencing protocol is required or the operation remains closed.
   In particular the distinct MemesDbContext is not covered by a Users
   operation scope: each protected operation needs its own proven end-to-end
   enforcement, and one without it stays unavailable.
   No check at circuit establishment alone or stale cached result is sufficient.
   Alternative: cookie expiration or client timer alone; rejected because
   neither enforces server authorization or the absolute cap.

5. **Native is not Web by assumption.** Keep MAUI native Fusion session and
   system-browser handoff closed until a separately reviewed mechanism binds
   the intended app and session, handles replay/expiry and safely returns
   control. No session token in a deep link is selected here. Do not equate
   browser cookie scope with native session scope.

6. **Whole-path data handling.** Current confirmation commands serialize
   `Session` and `ConfirmationCode`; `ToString()` redaction does not prove
   serializers, command journals, logs, traces, exception handlers, telemetry,
   proxies, backups or support exports omit those values. Inventory each path
   and retention, apply reviewed data minimization, access control, expiry and
   deletion policies, and verify on synthetic values with sanitization both
   enabled and disabled. Disable or safely restructure unsafe capture before
   exposure; never rely solely on Fusion sanitization. Avoid logging session
   IDs, codes, passwords, bearer material or sensitive command payloads.
   Do not inspect or disclose existing real credentials or journal contents.

## Risks / Trade-offs

- [Unknown-result race or server crash] -> Require durable fencing and verify
  transaction ordering and cross-host behavior; block recovery until proven.
- [Existing four-digit verifier and Fusion journal contain sensitive material]
  -> Security review and remediation are prerequisites for public exposure;
  do not infer safety from current local-only behavior.
- [Session fixation, CSRF, circuit lifetime or stale cached auth] -> Review and
  validate end-to-end before exposure; fail closed if context is uncertain.
- [Availability versus privacy in rejection messages] -> Define safe external
  mapping and rate limits during security review, not by exposing local enums.
- [30/90 policy conflicts with restoration or background activity] -> Owner
  selected limits remain fixed; verify the delegated pre-commit admission and
  activity model, including its conservative origin and post-deadline commit.

## Migration Plan

No schema migration, endpoint or rollout in this partially applied change. Future work
must specify deployment, existing-session handling, rollback and a safe isolated
validation environment before implementation. Existing closed forms and local
Users remain the fallback; rollback must not reopen an obsolete boundary.

## Open Questions

- Prove Users-only shared context/shard, account-first ordering, nested
  transaction rollback and replay/journal semantics; select an alternative
  or keep the boundary closed if they cannot be demonstrated.
- Verify clock health, no-grace policy and concurrent multi-host renewal for
  the delegated 30/90 model; strict commit-time enforcement is not claimed.
- Review external error granularity, privacy, throttling and mail delivery.
- Select native handoff and platform binding separately. These are explicit
  blockers to implementation or exposure, not implied approvals.
