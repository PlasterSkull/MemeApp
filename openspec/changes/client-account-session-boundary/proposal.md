# Proposal

## Why

MA-44 has closed forms but no trustworthy client-facing outcome or session
boundary. Completing a form callback cannot establish authentication; the
local Users operations and session-bearing commands are not a public API.

## What Changes

- Specify an outcome-aware client interaction contract and server-owned
  session boundary for a future integration, including failed and unknown
  outcomes without claiming code delivery or authentication.
- Specify fail-closed recovery after an unknown confirmation, fresh password
  and new code, device-local revocation, and server-enforced 30-day sliding
  inactivity and 90-day absolute limits.
- Require per-operation reauthorization, durable issuance and recovery
  identity, and whole-path handling of sensitive serialized data. The
  implementation details and their security remain unverified.
- Keep account routes, backend exposure and native handoff closed pending
  independent security review and the specific gates in the design.

## Capabilities

### New Capabilities

- `client/account-session-boundary`: Outcome-aware client interaction and
  requirements on the trusted session boundary.

### Modified Capabilities

None. Existing `server/account-sign-in` remains local-only; this proposal does
not modify its requirements or make its internal enums an external contract.

## Impact

Client and Server design across UI.Core, ServerHost, Users and Fusion session
composition; future native integration depends on a separately selected handoff.
The first limited apply added an unused outcome enum; a later closed-dev step
made it public for the non-routable UI.Core `AccountFlow` and added local
stage handling through host-supplied callbacks. A subsequent closed-dev adapter
and host component call existing Users/Fusion contracts, but are not mounted
or registered and have not been exercised against a backend. The session
boundary remains proposed and unimplemented; this
is not a public endpoint, verified security or completion of MA-44. Public
deployment remains subject to its stated gates. No tests or shared services
are authorized by this proposal.
