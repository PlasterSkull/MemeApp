# Proposal

## Why

The owner selected MudBlazor for MemeApp UI. The existing closed account forms
and shared web/native shell do not yet configure that library or establish that
its selected package works with the project's .NET 11 hosts.

## What Changes

- Add the centrally pinned MudBlazor 9.4.0 package to the existing shared UI and
  compose the minimum required services, providers and assets in the existing
  web and native hosts.
- Adapt the existing, non-routable confirmation form as the first real component,
  retaining code-as-text, validation, busy, cancellation and safe-error
  behavior; retain the registration and sign-in components.
- Keep account commands and endpoints closed, and preserve the separate
  `account-client-authentication` change and its open verification gates.
- Verify target project builds separately and record any unavailable host or
  platform; do not claim compatibility from package metadata alone.

## Capabilities

### New Capabilities

- `client/interactive-component-host`: Interactive shared component support in
  the existing web and native shells, without exposing account operations.

### Modified Capabilities

None. The in-flight `account-client-authentication` delta is a dependency and
remains separate; its closed-form requirements continue to apply.

## Impact

Client category: UI.Core, its closed confirmation form, ServerHost composition
and assets, NativeHost composition and assets, and the MudBlazor package
already versioned centrally. No backend command, account route, session,
public authentication, database, mail service or real user data is introduced.
MA-44 and PR #59 must not be merged without the owner's personal approval.
