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
- Before the confirmation-lock follow-up, source inspection showed that an
  invalid submission retained the unknown-outcome warning, while a later
  valid callback or resend cleared it. This is historical for confirmation:
  the current component blocks both actions after a thrown or cancelled
  callback. Registration and sign-in still clear their warning on a new valid
  callback. The host remains responsible for recovery.
- The confirmation lock is local to the component instance and resets on
  remount. A callback that completes normally while the host supplies an
  `ErrorMessage` does not activate that lock, even if the host considers the
  outcome uncertain. A future integration needs an explicit typed outcome and
  trusted host/server recovery state; this form is not a security boundary.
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
- At commit `0a8c32d64674df81db67cb4832bbf53fbce797c4`, the same UI.Core
  build succeeded without restore, warnings or errors. That commit changes the
  form fallback method to POST; it does not make fallback submission safe.
- In an isolated loopback-only temporary Blazor host with synthetic callbacks
  and data, manual browser interaction exercised the actual UI.Core components
  with the same form source as `0a8c32d`: empty registration showed three field
  errors; valid registration reached a synthetic callback and cleared the
  password; confirmation preserved leading zeroes, cleared the code and showed
  an unknown outcome on a cancelled callback; a subsequent invalid submit
  retained that warning and showed a field error. A simultaneous host error
  remained visible. These are historical observations from before the later
  confirmation-lock change; the current confirmation form blocks input after
  an unknown outcome instead. A held sign-in callback disabled its fields and submit
  button until completion; a throwing resend showed the generic warning.
- The browser accessibility tree exposed the expected labels and alerts; one
  keyboard Tab moved from login to email, and an invalid code input referenced
  its error with `aria-describedby`. This is a limited manual inspection, not
  a comprehensive accessibility or screen-reader assessment.
- An initial manual-host misconfiguration left the forms noninteractive: a
  submission used the browser's default GET and navigated to a URL containing
  a query. Only empty synthetic inputs were submitted in that observation.
  The current inputs have no HTML `name` attributes; this observation did not
  demonstrate that the browser transmitted their values. The POST fallback in
  `0a8c32d` avoids placing form fields in the URL, but a future host must still
  guard against fallback submission and credential processing when
  interactivity is unavailable, including if input markup later changes.
- The initial temporary-host startup selected the user-profile data-protection
  repository before isolation was configured. No key write there appeared in
  the observed log, but reads or writes there cannot be ruled out. Subsequent
  runs used a temporary key repository and ephemeral provider; generated
  throwaway local artifacts were retained rather than deleting user data.
- `openspec validate account-client-authentication --strict` succeeded after
  the evidence and task wording updates. This validates the planning artifacts,
  not the form behavior.
- These observations do not prove complete accessibility, production-host or
  MAUI behavior, successful authentication or security. No tests, real account
  backend, database, Redis or mail service were run; no automated tests were
  added or executed.
- After quality review, UI.Core built with zero warnings and errors following
  the confirmation lock and registration login-error wording changes. In a
  temporary loopback-only browser host using in-memory Data Protection and
  synthetic callbacks, cancellation of confirmation and of resend each showed
  the recovery warning and disabled the input and both buttons. Reload
  recreated the form and reset its lock; the lock is not a security boundary.
  The host and browser tab were stopped. This inspection does not verify
  actual host behavior, server-side recovery, accessibility or security.
