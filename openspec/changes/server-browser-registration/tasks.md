# Tasks

All tasks require a new, explicit apply assignment; this proposal executes none.

## 0. Separately authorised isolated-development slice

- [x] 0.1 Implement the explicitly opted-in, loopback-only synthetic browser flow and session-scoped synthetic mailbox in existing UI.Core and ServerHost, with `.invalid` data only, CSRF/Host/Origin checks and atomic synthetic account creation.
- [ ] 0.2 Verify disabled defaults, invalid configuration, independent sessions, hostile Host/Origin, CSRF, replay and races using synthetic data; document limitations and exact review commit.

## 1. Identity boundary

- [ ] 1.1 Audit Users.Contracts/Core, email mutations and prototype AccountService against this base; record an explicit collision-safe Identity-to-Fusion mapping and transaction boundaries, validated with two synthetic identities; stop if they cannot be reconciled.
- [ ] 1.2 Add minimal account contracts and scoped operations in existing Users projects; verify email-only pending intents, password policy, unique normalized email/login and concurrent duplicate completion using synthetic data. Reject or discard all earlier supplied credentials.
- [ ] 1.3 Audit all authentication entry points and profile email updates for confirmed-email bypass; verify unconfirmed denial and confirmation invalidation on email change, without enabling a session or private API.

## 2. Confirmation and delivery

- [ ] 2.1 Implement email-bound 128-bit random code and atomic one-use consume, confirmed account creation, chosen login/password hash and pending-intent closure. Verify attacker pre-registration followed by victim-chosen credentials, failed attacker login, invalid/expired/wrong-email/replay, parallel consume, duplicate email/login, conflict retry and injected rollback against the selected disposable relational provider.
- [ ] 2.2 Implement serialized non-invalidating resend, fixed expiry, per-issuance budget/cooldown and durable protected encrypted redelivery; test concurrent request/resend/confirm/expiry, budget exhaustion, coalescing, delayed stale delivery, worker race, restart, duplicate intents and send failure. Verify post-expiry recovery, key protection and ciphertext/work cleanup.
- [ ] 2.3 Implement and test generic valid-format responses for existing/new/confirmed/cooldown/exhausted/failing delivery and password-free validation feedback; only disclose login conflict after valid code proof, and measure/document timing distributions and budget.

## 3. Browser and HTTP boundary

- [ ] 3.1 Add accessible email-first registration, resend and manual-code plus fresh login/password completion presentation to UI.Core and host-owned endpoints to ServerHost; verify direct GET, refresh, submit and route isolation with browser fixtures.
- [ ] 3.2 Implement CSRF-protected POST and read-only GET confirmation, fixed local redirects and configured HTTPS canonical origin; verify forged CSRF, hostile Host/proxy headers, encoded external redirects and HTTP rejection.
- [ ] 3.3 Add challenge no-store/no-referrer, URL cleanup and safe logs; inspect synthetic response headers, host/proxy logs and telemetry and verify absence of challenge, passwords and third-party requests.
- [ ] 3.4 Add request/circuit scoped services and bounded email/IP/challenge/global quotas; verify two users, parallel circuits, reconnect, spoofed forwarded headers, distributed flooding, shared multi-instance atomic enforcement and fail-closed limiter outage with fixtures. Document budget starvation, shared-network impact and operator recovery without promising zero DoS.

## 4. Integration and gates

- [ ] 4.1 Place test implementations in `test-impl/account-registration`; run synthetic end-to-end attacker pre-registration/victim completion, non-mutating GET, manual code, fresh credentials, resend, expiry/recovery, failure and scanner GET/JS/POST/code-extraction tests and record results.
- [ ] 4.2 Run isolated build and relevant automated tests; report exact commands, environment and failures, including real-provider limitations, with no external mail or real credentials.
- [ ] 4.3 Produce a security evidence matrix for transactional races, scanner residual, privacy, admission, distributed limits and durable protected keyring/restore; keep external exposure blocked for missing evidence and request independent review of exact implementation SHA.
