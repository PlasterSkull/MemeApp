# Design

## Context

The existing UI.Core forms invoke nullable direct `Func<..., Task>` delegates;
completion does not say whether a challenge was accepted. Users commands are
registered as Fusion `RpcServiceMode.Local` and require a trusted `Session`.
That registration alone does not establish that no other adapter or route can
reach the commands; a complete exposure inventory remains a gate.
Sign-up returns `AwaitingConfirmation`, `LoginOrEmailUnavailable` or
`TryAgainLater`; sign-in returns `InvalidCredentials`,
`AwaitingSignInConfirmation`, `AwaitingSignUpConfirmation` or `TryAgainLater`.
The latter distinction determines which internal confirmation handler runs.
Awaiting does not prove email delivery; the configured sender is a stub.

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

## Goals / Non-Goals

**Goals:** Define a reviewable outcome model and fail-closed Web boundary,
including race-safe recovery and authoritative session limits.

**Non-Goals:** Implement a public endpoint, select the native handoff, claim
delivery, perform a security assessment, or resolve production storage and
deployment. This plan alone does not authorize implementation.

## Decisions

1. **Outcome contract, not callback completion.** A future client-facing
   adapter returns a closed tagged result: `AwaitingCode` (opaque attempt
   state owned by the trusted boundary, no delivery claim), `Rejected`,
   `RetryLater`, `Confirmed`, or `Unknown`. Confirmation purpose remains
   server-side and is never selected by a caller-provided enum. `Confirmed`
   requires a verified committed operation and authoritative current-session
   observation; a mere successful transport or local callback is not enough.
   Invalid or unknown tags and interrupted requests map to `Unknown`.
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

   Start/issuance also needs an operation identity persisted before side
   effects: a lost response must reconcile the same attempt, not blindly
   reissue or claim delivery. Persist no raw password or code in that record.
   Current sign-in can replace a same-purpose challenge for the same user or
   session; another device's new challenge can therefore invalidate this one.
   A replaced, stale, expired or uncertain challenge returns a generic safe
   outcome and never authorizes or asserts which other device acted. Map the
   two internal confirmation purposes server-side; do not silently try both.
   Delivery and partial failure after a committed challenge remain unknown
   until a reviewed reconciliation design handles them.

4. **Authoritative time and revocation.** Enforce inactivity from the last
   qualifying server activity and a fixed absolute deadline from authenticated
   session creation, on the trusted side for every protected operation;
   never extend the absolute deadline. Define qualifying activity, clock,
   clock-skew policy, renew threshold and cross-host consistency before
   implementation. Candidate policy for review: use the durable database
   authoritative current time read after acquiring the session serialization
   lock (not a transaction-start timestamp that can be stale), set the
   immutable absolute start at the
   first successful authentication commit for that session generation, and
   count only successfully authorized user-initiated protected operations as
   activity; polling, reconnect, failed requests and renewal do not count.
   No grace period extends either deadline. Clock health and database failover
   semantics must be checked; persisted activity never moves backward and
   ambiguous or backward time fails closed.
   Expired, revoked, unavailable or indeterminate state fails
   closed. Renewal must not resurrect a revoked/expired session. Ordinary
   sign-out revokes only the currently bound device session and clears relevant
   client state; a lost response is not proof of revocation. A protected
   mutation, renewal, expiry and revoke share a durable session-generation
   check and serialization point: if revoke or expiry wins, the later mutation
   cannot commit; if a mutation commits first, revocation blocks later commits.
   For external effects that cannot share that transaction, a reviewed
   downstream fencing protocol is required or the operation remains closed.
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
  selected limits remain fixed; qualifying activity and start time need
  explicit review rather than silently changing the policy.

## Migration Plan

No schema migration, endpoint or rollout in this planning change. Future work
must specify deployment, existing-session handling, rollback and a safe isolated
validation environment before implementation. Existing closed forms and local
Users remain the fallback; rollback must not reopen an obsolete boundary.

## Open Questions

- Verify whether the proposed durable record, same-transaction ordering and
  database clock can be implemented with current Fusion/Users persistence;
  select an alternative or keep the boundary closed if they cannot.
- Review qualifying activity, clock-health handling, no-grace policy and
  concurrent multi-host renewal against the owner's 30/90 requirements.
- Review external error granularity, privacy, throttling and mail delivery.
- Select native handoff and platform binding separately. These are explicit
  blockers to implementation or exposure, not implied approvals.
