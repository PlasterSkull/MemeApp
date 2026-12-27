# Design

This design records the first, closed-form stage. The subsequent
`client-mudblazor-account-ui` change adds the selected UI dependency and host
composition; it does not relax the account route, session or security gates.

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
- Form callbacks are nullable `Func<..., Task>` delegates, invoked directly
  rather than through `EventCallback`: the host must return the actual task
  and must not hide a cancellation or wrap it in an `EventCallback` that
  suppresses it. A thrown exception or cancelled returned task is caught
  without logging or displaying details and shown as an unknown outcome, not
  a confirmed rollback. Registration and sign-in retain their warning until
  the next valid callback. The confirmation form instead locks input, submit
  and resend after an unknown outcome and explains that a new sign-in and code
  will be needed but safe recovery is not available yet. Completion alone is
  not a success or delivery signal. This component-local lock does not survive
  remounting and is not a security boundary: a future host must enforce the
  approved recovery flow, including safe handling of a possibly created session.
- A host may supply only a sanitized presentation error through `ErrorMessage`;
  it owns clearing or replacing that message. The host error and a local
  unknown-outcome message are rendered independently, so an updated host
  message is not masked. Since direct delegates bypass the parent component's
  `EventCallback` rendering convention, a future parent that changes its own
  state must explicitly schedule its own render on the renderer dispatcher.
  Integration and dispatcher behavior remain unverified.
- Disable inputs during callbacks and clear the submitted password or code
  before awaiting the host; reset validation state so clearing does not create
  a spurious field error. This is not a guarantee of erasing immutable strings
  or values retained by the host. A future host owns the session lifecycle.
- Forms use POST as the HTML fallback so that a submission before interactivity
  does not put form fields in a URL. The current inputs have no HTML `name`
  attributes, and transmission of their values by a fallback was not observed.
  POST does not make fallback submission safe or functional: a future host
  must gate rendering and actions until an interactive circuit is ready and
  prevent unhandled fallback requests from accepting, logging or processing
  credentials. The closed stage adds no route.
- The parameterless resend callback is only a UI intent, not an implemented
  Users API. A future integration must choose and validate the session-bound
  operation, context, throttling and error mapping before wiring it.
- Follow labels, input types and error associations in the components. The
  first stage introduced no UI package; the subsequent change adds MudBlazor.

## Risks / Trade-offs

- [Forms are not an authentication feature] → They remain unreachable by
  routes and need a later security-reviewed integration.
- [External presentation messages may reveal secrets] → The future host must
  supply only safe messages; never pass exception or credential text.
- [Limited runtime and accessibility evidence] → The synthetic loopback host
  exercised selected interactions and a small keyboard/accessibility-tree
  inspection. Production and MAUI hosts, screen readers and complete behavior
  remain unverified; see evidence.md for the precise scope.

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

## Follow-up: MudBlazor and host integration

The first closed-form stage introduced no UI package or host wiring. The
separate `client-mudblazor-account-ui` change subsequently references centrally
pinned MudBlazor 9.4.0 in UI.Core, adds services, a shared theme provider and
host CSS/JS, and adapts the closed confirmation form's buttons. It does not
add an account route or connect backend operations.

The package supplies a net10.0 asset selected for net11.0; separate Web,
Windows and Android builds and a synthetic browser inspection are recorded in
that change's evidence. They do not establish actual ServerHost or MAUI WebView
runtime compatibility, CSP, accessibility, security, safe noninteractive
fallback or account integration. A compact dialog was not implemented or
inspected. These checks and the security gates remain open; see the subsequent
change for the precise evidence and limitations.
