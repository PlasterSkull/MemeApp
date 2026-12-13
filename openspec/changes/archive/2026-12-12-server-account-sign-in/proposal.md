# Proposal

## Why

MA-40 needs one server-side account flow for development and production. A
synthetic browser account is not a Users account. This increment implements
local backend operations without opening registration or sign-in to clients.

## What Changes

- Accept login, email and password at registration. Confirm with a code in
  the initiating session, then sign in. Allow an unconfirmed user to resume
  registration by proving the password with either login or email.
- Require a password and a fresh email code for subsequent interactive
  sign-in. Use PostgreSQL for account, session and attempt state, and Redis
  for temporary code verification through a shared cache contract.
- Provide one no-delivery mail adapter. Remove the synthetic host routes,
  cookie, store and page rather than maintaining a second implementation.
- Keep account reads. Remove unused profile-update and deletion commands.
  Logout, client persistence, public endpoints, migrations and real delivery
  are out of scope.

## Capabilities

### New Capabilities
- `server/account-sign-in`: Local registration, confirmation and interactive sign-in.

### Modified Capabilities
None.

## Impact

Users contracts and core, server mail/cache infrastructure, Aspire resource
references, and removal of the synthetic path from ServerHost/UI. See the
[MA-40 plan](../../../../docs/global-plans/server-accounts-plan.md) for product decisions and
deferred work. No deployment or change to a running database is required.
