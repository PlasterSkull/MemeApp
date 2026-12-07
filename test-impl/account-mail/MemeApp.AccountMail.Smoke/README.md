# Account mail delivery

`dotnet run --project test-impl/account-mail/MemeApp.AccountMail.Smoke` runs offline with an in-memory HTTP handler.

A host may opt in with `services.AddResendAccountMail(options => { ... })` and provide `ApiKey`, `From`, `ConfirmationUrl`, and `PasswordResetUrl`. Load the key from a secret manager, not source control. The sender uses the Resend email API and requires a verified sender/domain and appropriate provider configuration. It does not configure any host by itself.

The configured HTTPS URLs must point to trusted application pages that read `userId` and `token` from the fragment, remove it from browser history immediately, and submit the values securely to the account operations. These pages do not exist yet. Avoid third-party scripts, analytics, open redirects, and logging of fragments, request bodies, tokens, or provider credentials. Email links and the provider necessarily receive credentials; fragments only avoid sending them in ordinary initial HTTP requests.

Delivery is synchronous and a provider failure is surfaced to the caller. There is no durable queue, retry, deduplication, delivery monitoring, or verified end-to-end integration. Registration currently creates the account before delivery; a failed email does not roll back account creation. A real host must address recovery, rate limiting, anti-enumeration, secret rotation, data protection, and provider operational requirements before deployment.
