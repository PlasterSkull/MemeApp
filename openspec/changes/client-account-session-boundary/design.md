# Design

## Context

The existing UI.Core forms invoke nullable direct `Func<..., Task>` delegates;
completion does not say whether a challenge was accepted. Users commands are
registered as Fusion `RpcServiceMode.Local` and require a trusted `Session`.
Sign-up returns `AwaitingConfirmation`, `LoginOrEmailUnavailable` or
`TryAgainLater`; sign-in returns `InvalidCredentials`,
`AwaitingSignInConfirmation`, `AwaitingSignUpConfirmation` or `TryAgainLater`.
The latter distinction determines which internal confirmation handler runs.
Awaiting does not prove email delivery; the configured sender is a stub.

The centrally pinned Fusion 16.2.45 tag resolves to source commit
`ee2af59fc5a09473bbedf244d53e36e46f5ae8c9` in the local official checkout.
At that commit `SessionMiddleware` reads a session cookie and sets the scoped
resolver, creates a new session if necessary, and optionally consults an
`ISessionValidator`. Its defaults include a 28-day cookie and cookie renewal,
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
   for each operation. Explicitly guard credentials before interactivity.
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
   reconciliation and races remain security-review blockers. A server crash,
   transport loss and simultaneous confirmation/recovery must be covered.

4. **Authoritative time and revocation.** Enforce inactivity from the last
   qualifying server activity and a fixed absolute deadline from authenticated
   session creation, on the trusted side for every protected operation;
   never extend the absolute deadline. Define qualifying activity, clock,
   clock-skew policy, renew threshold and cross-host consistency before
   implementation. Expired, revoked, unavailable or indeterminate state fails
   closed. Renewal must not resurrect a revoked/expired session. Ordinary
   sign-out revokes only the currently bound device session and clears relevant
   client state; a lost response is not proof of revocation.
   Alternative: cookie expiration or client timer alone; rejected because
   neither enforces server authorization or the absolute cap.

5. **Native is not Web by assumption.** Keep MAUI native Fusion session and
   system-browser handoff closed until a separately reviewed mechanism binds
   the intended app and session, handles replay/expiry and safely returns
   control. No session token in a deep link is selected here. Do not equate
   browser cookie scope with native session scope.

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

- Select safe challenge/session fencing storage and transaction boundaries;
  define logout/recovery behavior when an old session cannot be identified.
- Define qualifying activity, session clock origin, expiry grace and concurrent
  multi-host renewal without weakening 30/90 or cross-device isolation.
- Review external error granularity, privacy, throttling and mail delivery.
- Select native handoff and platform binding separately. These are explicit
  blockers to implementation or exposure, not implied approvals.
