# Proposal

## Why

MA-15 needs a browser registration foundation without mistaking prototype account operations or an anonymous shell for a secure host. A confirmed mailbox must not be confused with a native session or permission to access private data.

## What Changes

- An explicitly opted-in, loopback-only Development prototype may exercise a separate synthetic registration and per-browser synthetic mailbox in the existing UI and host. It is not the MVP registration implementation, does not use real email or accounts, and does not satisfy or relax any requirement or gate below.
- Propose email-first browser registration: the mailbox holder enters an emailed code and chooses the final login and password in the same completion action; anonymous requests cannot set or reserve those credentials.
- Specify a server-side confirmed-email boundary, atomic single-use confirmation and credential establishment, synthetic delivery, bounded non-invalidating resend and negative tests; all remain requirements, not claims about existing code.
- Set explicit pre-exposure and independent security review gates. This is planning only; implementation requires a separate apply instruction.
- Exclude browser handoff on Windows/Android, native authentication/session, OAuth/OIDC, recovery, private data access, real mail services and production rollout. No automatic sign-in or session is created by confirmation.

## Capabilities

### New Capabilities
- `server/browser-registration`: Anonymous browser registration, delivery and confirmation boundaries.

### Modified Capabilities

None; the baseline has no archived capability specs. Coordinate with the in-flight `client-shared-shell` and `server-private-metadata-read` changes without treating their task status as authentication evidence.

## Impact

Client and Server, with operational Infrastructure gates: existing Users.Contracts/Core, Apps.UI.Core, Apps.ServerHost and synthetic tests under `test-impl/account-registration`. Inspect and selectively adapt `Experiments/Accounts/MemeApp.Accounts.Prototype` behavior, not its project as the new production boundary. No existing product code or services are changed by this proposal. Issue: https://github.com/PlasterSkull/MemeApp/issues/15.
