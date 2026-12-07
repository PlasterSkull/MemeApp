# MA-15 isolated development vertical

This is **not MVP registration**, real email confirmation, sign-in or private API access. It creates only process-local synthetic accounts. The in-memory SQLite database and session-cookie mailbox are not equivalent to a durable store or a real independently controlled email mailbox. Anyone with access to the browser session or local machine may see synthetic mailbox content. Never enter real email, real credentials, or sensitive data. The prototype deliberately permits only `.invalid` email addresses. No SMTP is used.

## Run (Windows PowerShell, from repository root)

Use an isolated development machine, a private browser profile, and invented values only. Port 5188 must be free. No external interface is configured.

```powershell
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:SyntheticRegistration__Enabled = 'true'
Remove-Item Env:ASPNETCORE_URLS -ErrorAction SilentlyContinue
dotnet run --project src/dotnet/Apps/MemeApp.Apps.ServerHost --no-launch-profile
```

Open `http://127.0.0.1:5188/_synthetic` in a browser. Request a code, copy it from that browser's synthetic mailbox, then submit email, code and newly invented credentials. Stop the host to discard all data. The default host does not map this endpoint. Setting URLs or Kestrel endpoints, or enabling the slice outside Development, aborts startup. This local HTTP-only mode uses HttpOnly, SameSite=Strict session and antiforgery cookies without Secure because it cannot use HTTPS without certificate configuration; this is **not suitable for deployment**. It checks the fixed Host, source/destination loopback addresses, POST Origin and antiforgery token. `Referrer-Policy: same-origin` avoids cross-origin referrers while permitting browsers to send the required non-null Origin; codes never appear in URLs.

## Evidence

* Base `45970c45a229ad6890b5d514479e16a39de5f269` tree `2b5921c8c8defa4ccf877db28f7562bac64bdba4` matches GitHub integration commit `e5ff19361e7fa5dd53c1d106c8333adc04811963` tree. Before changes worktree was clean, the workspace had one active worker and no Git index conflicts/locks were observed.
* .NET SDK 11.0.100, Windows, target net10.0. `dotnet build src/dotnet/Apps/MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj --no-restore --nologo` succeeded with zero warnings and errors after an initial compile error was corrected. Restore and build used a unique temporary NuGet/cache and CLI home.
* A real browser visited the fixed loopback URL, submitted `browser-check@example.invalid`, saw the synthetic mailbox code, submitted it with a new synthetic login/password, and saw “Synthetic account created”; the mailbox then became empty.
* `python test-impl/account-registration/vertical-http-checks.py` against the running opted-in host passed Host/Origin/CSRF rejection, `.invalid` restriction, distinct browser-cookie sessions, wrong code, replay, two simultaneous completions with one winner, and unique-login rollback/retry. These are HTTP checks, not a multi-node or production-provider proof.
* `python test-impl/account-registration/vertical-startup-checks.py` passed default 404, refusal in Production, refusal with configured URLs and refusal with configured Kestrel endpoints. The startup checks confirmed `DOTNET_GENERATE_ASPNET_CERTIFICATE=false` in their inherited child environment.
* Initial build with a new `DOTNET_CLI_HOME` printed the standard message that an ASP.NET Core development HTTPS certificate was installed. No `dev-certs` or trust command was issued. The coordinator's read-only comparison of three CurrentUser/My localhost certificate metadata entries with an earlier observation found the same Subject/FriendlyName/NotBefore/NotAfter/HasPrivateKey; this does not prove all certificate stores or attributes were unchanged. No certificate was modified or removed in response. Subsequent dotnet processes inherited `DOTNET_GENERATE_ASPNET_CERTIFICATE=false`. Startup also logged the standard Data Protection key-repository discovery, while the synthetic antiforgery provider uses an ephemeral provider.

## Remaining gates

Original OpenSpec tasks 1.1–4.3 remain unchecked, including Identity-to-Fusion mapping, admission and email-change audit, production transaction/provider races and rollback, protected durable redelivery and key management, scanner residual, generic timing and distributed abuse limits, actual mail, deployed TLS/proxy/log handling and independent security review of the exact implementation commit. The synthetic flow has no production identity integration, real mail, login or session. This is not permission for external exposure.
