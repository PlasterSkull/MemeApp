# Design

## Context

UI.Core already references the Users contracts and supplies shared Razor
components. ServerHost currently composes infrastructure only and NativeHost
has no account integration. Existing Users commands are local-only and must
not be passed directly to a client. See proposal.md for the staged scope.

## Goals / Non-Goals

**Goals:** Provide isolated, accessible forms whose inputs and callbacks can
be integrated later without inventing a transport or authenticated session.

**Non-Goals:** Routes, authentication, user sessions, device handoff, external
services, delivery, storage, server changes or claims of runtime verification.

## Decisions

- Implement non-routable Razor components in UI.Core. A future host supplies
  callbacks; no default implementation connects to a server. Compared with
  registering pages now, this avoids exposing an incomplete account flow.
- Validate the existing Users contract types at the form boundary, retaining
  confirmation codes as strings. Submit valid values only through explicit
  callbacks; never manufacture a success result or handle a session ID.
- Keep error output limited to messages supplied as an explicit presentation
  parameter, not arbitrary exceptions. Provide no persistent password or code
  storage. A future host owns asynchronous result handling and the approved
  session lifecycle.
- Follow labels, input types and error associations in the components rather
  than introducing a new UI package. No platform-specific dependency is needed.

## Risks / Trade-offs

- [Forms are not an authentication feature] → They remain unreachable by
  routes and need a later security-reviewed integration.
- [External presentation messages may reveal secrets] → The future host must
  supply only safe messages; never pass exception or credential text.
- [No runtime or accessibility checks] → Record the separately authorized
  build and remaining gaps; do not describe these components as proven working.

## Migration Plan

No schema, data or service migration. Revert the isolated source change if
necessary. Public integration is a separate MA-44 stage and requires a spec
update, selected session and handoff mechanisms, and separately authorized
security and runtime checks.

## Future MA-44 dependencies

The owner selected a sliding 30-day activity window and an absolute 90-day
session limit; renewal and per-device revocation remain to be designed and
verified on a trusted server boundary. The MAUI handoff and platform binding
remain unselected. The Redis verifier and Fusion journal risks must be resolved
before real use. Offline behavior must not imply a new cache-access policy.
