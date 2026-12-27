# Tasks

## 1. Shared dependency and closed component

- [x] 1.1 Add the centrally versioned MudBlazor reference to UI.Core and
  verify the project's restore and build, recording the selected asset and
  any warnings or failure.
- [x] 1.2 Adapt the existing closed confirmation form with MudBlazor buttons,
  retaining the text input, callbacks, validation, busy and unknown-outcome
  contract; inspect the diff for routes, secret exposure and fallback changes.

## 2. Existing hosts and verification

- [x] 2.1 Register required Mud services, providers and assets in the existing
  interactive shared subtree and web host; build the actual ServerHost and
  record the result without launching an account backend.
- [x] 2.2 Register required Mud services and assets in NativeHost; build the
  available Windows and Android targets separately and record each result or
  unavailable prerequisite without modifying device or network settings.
- [x] 2.3 Inspect the closed confirmation component manually with synthetic
  data in an isolated host, including keyboard submit, busy and callback
  failure; record limitations and do not add or run automated tests.
- [x] 2.4 Inspect the final diff and OpenSpec for noninteractive fallback,
  routes and backend exposure; record any remaining host, accessibility,
  security and production runtime gaps.

## Workflow follow-up

- Preserve the separate `account-client-authentication` change and its open
  verification gate.
- Require independent review and the owner's personal approval before merging
  any MA-44 changes.
