# Proposal

## Why

MemeApp's existing Web and MAUI clients have no integrated account flow.
This first MA-44 stage prepares shared, closed account forms and state without
claiming a functional end-to-end sign-in.

## What Changes

- Add accessible, non-routable registration, sign-in and confirmation
  components and local interaction states in UI.Core.
- Keep any future integration unavailable by default, with no account API,
  client credentials, host registration or network invocation in this stage.
- Preserve MA-44 as the broader outcome, including the owner's sliding 30-day
  inactivity and absolute 90-day session policy, device-only logout, trusted
  boundary, native system-browser handoff and security verification.

## Capabilities

### New Capabilities

- `client/account-authentication`: Closed account form and interaction states.

### Modified Capabilities

None at this stage. `server/account-sign-in` remains local-only; changing its
boundary requires a subsequent explicit spec delta once a safe external design
and its gates are agreed.

## Impact

Client category: UI.Core only. This first stage introduces no dependency, public
route, backend composition, session management, production configuration or
mail delivery. It is not a functional login, a complete MA-44 change or
evidence of runtime correctness. Tests and service launches are not authorized
by this proposal; a targeted UI.Core restore and build was separately authorized.
Issue: https://github.com/PlasterSkull/MemeApp/issues/44.

The subsequent `client-mudblazor-account-ui` change adds the selected MudBlazor
dependency and host composition without opening the account surface.
