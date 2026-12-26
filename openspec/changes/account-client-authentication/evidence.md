# Evidence

- The three new UI.Core components declare no `@page` route and are not
  referenced by a host or router in this change.
- Source inspection found no network client, session identifier, logger,
  persistent storage or success state in the new components. Their callbacks
  are supplied by a future host and disabled when no handler is present.
- Validation uses the existing Users contracts. The submitted password or code
  is cleared before awaiting a callback, with inputs disabled during the
  callback; this does not guarantee erasure of immutable strings, browser
  autofill or data retained by a host. Direct `Func` callbacks are awaited
  without `EventCallback` cancellation handling; thrown exceptions and
  cancelled returned tasks are intended to map to an unknown-result message.
  The host must return the actual task and not suppress its cancellation;
  this contract and parent re-render behavior are not runtime-verified.
- Source inspection shows validation returns before clearing the unknown-outcome
  warning for an invalid submission. A new valid callback or resend clears
  that warning; the host remains responsible for the recovery flow.
- Error messages supplied by a future host must not contain credentials,
  codes, session identifiers or raw exception details.
- At initial commit `2fdc5f9679acee45f5c7d558c4eb1548fe2630b2`, with
  separate owner permission, `dotnet restore
  src/dotnet/Apps/MemeApp.Apps.UI.Core/MemeApp.Apps.UI.Core.csproj` succeeded,
  followed by `dotnet build
  src/dotnet/Apps/MemeApp.Apps.UI.Core/MemeApp.Apps.UI.Core.csproj --no-restore`
  with zero warnings and zero errors. Referenced projects were included.
  At commit `246040cfe9e4e5d163f5177a09048ca4eec5f2b9`, the same
  `dotnet build ... --no-restore` command succeeded with zero warnings and zero
  errors, including the review fixes; no restore was needed for that build.
- `openspec validate account-client-authentication --strict` succeeded after
  the evidence and task wording updates. This validates the planning artifacts,
  not the form behavior.
- These observations and the build do not prove accessibility, runtime behavior,
  successful authentication or security. No tests, application launches or
  service connections were performed.
