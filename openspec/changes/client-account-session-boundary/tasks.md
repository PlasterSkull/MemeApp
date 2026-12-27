# Tasks

## 1. Decisions and review gates

- [ ] 1.1 Obtain independent security review of the proposed result mapping,
  scoped session binding, each HTTP/circuit/reconnect operation, adapter
  inventory and noninteractive fallback, including validator replacement;
  record findings and a decision for each before implementation.
- [ ] 1.2 Design and review durable recovery fencing, transaction ordering,
  attempt identity before issuance, challenge replacement, crash recovery,
  cross-host races, session retirement and lost replies; record invariants
  and fail-closed behavior before implementation.
- [ ] 1.3 Agree qualifying activity, authentication clock origin, expiry
  consistency, external effects and device-only revocation with the
  owner-selected 30/90 limits; record the decisions without changing limits.
- [ ] 1.4 Review code-verifier, journal, throttling, error disclosure and mail
  risks; inventory serialization, logs, traces, exports, backups and retention,
  including sanitizer-off behavior, and record remediation and exposure gates.

## 2. Closed implementation, only after gates and explicit apply

- [ ] 2.1 Implement outcome-aware client state and server-owned session
  adapter without public routes; build affected projects and inspect the diff
  for session IDs, secrets, fallback and accidental backend exposure.
- [ ] 2.2 Implement reviewed fenced unknown-confirmation recovery and
  device-only session lifecycle; document storage and rollback and build the
  affected projects without accessing existing services.
- [ ] 2.3 Implement and document authoritative 30/90 enforcement and
  revocation consistency; build and record limitations without treating
  cookie expiration as authorization.

## 3. Integration gates

- [ ] 3.1 With separately authorized isolated services and synthetic data,
  validate issuance reply loss, cross-device replacement, missing results,
  both commit/recovery orderings, repeated recovery after lost replies, crash,
  two hosts, reconnect, validator failure, expiry, concurrent revoke and
  device logout; record configuration, evidence and unresolved failures.
- [ ] 3.2 With explicit owner direction on tests, create or run only the
  authorized regression coverage; until then leave this task open.
- [ ] 3.3 Review actual Web runtime, accessibility, CSP, CSRF, fixation,
  trusted context, safe fallback, sensitive logging and serialization with
  sanitization enabled and disabled using synthetic data; record independent
  findings and keep routes closed until all applicable gates pass.
- [ ] 3.4 Select and separately review native browser-to-app handoff and
  platform binding before any MAUI authentication exposure; verify on
  authorized isolated devices and document unsupported targets.

## Workflow follow-up

- This is planning only; implementation requires a separate explicit apply
  request and the decision/review gates above.
- No shared services, tests or production rollout are authorized by this plan.
- Obtain independent review of the exact implementation SHA and the owner's
  personal approval before merging MA-44.
