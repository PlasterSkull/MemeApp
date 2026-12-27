# Evidence

- UI.Core restore and `dotnet build ... --no-restore` succeeded after adding
  MudBlazor 9.4.0, with zero warnings and errors. Its `project.assets.json`
  selects `lib/net10.0/MudBlazor.dll` for `net11.0`. This is a compilation
  result only, not a runtime or platform compatibility guarantee.
- No automated tests have been added or run.
- After replacing the confirmation form's two buttons with MudButton, the
  UI.Core `--no-restore` build succeeded with zero warnings and errors.
  Static inspection found no new route, server call or secret logging in that
  component; at that point interactive behavior had not yet been inspected.
  The later synthetic interaction inspection is recorded below.
- ServerHost restore and `--no-restore` build succeeded with zero warnings and
  errors after wiring the UI module and assets. Its generated static-asset
  endpoint manifest includes the MudBlazor CSS and JS routes. The host was not
  launched; this does not prove runtime loading or provider behavior.
- NativeHost Windows build with `NativeWindowsOnly=true` and Android build
  with `-f net11.0-android` succeeded separately with zero warnings and errors.
  Their generated static-asset manifests list MudBlazor CSS and JS. Neither
  native host was launched; actual WebView loading and platform behavior are
  not verified.
- An initial Android-specific restore incorrectly passed `TargetFramework` as
  a global property and produced `NETSDK1005` for five referenced net11.0
  projects. A normal NativeHost restore without that global property restored
  their expected targets; the subsequent Android build succeeded as above.
- A temporary loopback-only browser host used the actual UI.Core layout and
  confirmation component, MudBlazor 9.4.0, synthetic callbacks, an isolated
  browser profile and an in-memory data-protection key repository. Manual
  interaction showed Enter submitted a four-character code with leading
  zeroes; invalid input showed an error; cancellation showed an unknown outcome
  that remained visible on a subsequent invalid submit; a held callback
  disabled the input and both buttons until released. This is historical:
  after the later confirmation-lock change, invalid resubmission is blocked
  after an unknown outcome. The browser console had no entries at that
  inspection. The host was stopped afterward.
- This manual inspection is limited to one synthetic interactive browser host,
  not actual ServerHost, Windows or Android WebView, screen readers, complete
  accessibility, noninteractive fallback or security. No account backend or
  existing database, Redis or mail service was launched.
- Final source and specification inspection found no new account routes or
  backend registrations. The unchanged POST fallback is not a security
  boundary; a future host must prevent submission before interactivity.
  Existing Mobile.Routing uses a minimal service container. Inspection of
  MudBlazor 9.4.0 source at b0319b7b84975ee4440723f128a92cd678c04778
  shows MudThemeProvider injects IJSRuntime, which that harness registers;
  its base component has no injected services. This is not a test result and
  does not establish that the existing harness or actual hosts work.
- Both changes passed strict OpenSpec validation and tracked changes passed
  git diff --check; no tests were modified or run. Independent review, actual
  host runtime, accessibility, CSP, security and owner approval remain open.
- After review of bcb4265, a separate temporary loopback-only host rendered the
  actual shared AppRouter, AppLayout and home page with Mud services and asset
  references in an isolated browser profile; the home heading and closed
  registration message appeared and the inspected browser console was empty.
  Its Data Protection repository was in memory; the host and tab were stopped.
  A separate PowerShell asset HTTP check failed before returning a status because
  Invoke-WebRequest required an unavailable interactive prompt. No asset HTTP
  status is claimed. This synthetic host is neither actual ServerHost nor
  MAUI WebView and does not establish their runtime behavior or security.
- After review of 624c4c8, the same separate loopback-only synthetic shell host
  was restarted with its in-memory Data Protection repository. An isolated
  browser displayed the shared home page and the inspected console was empty.
  Separate curl HTTP requests to that host returned 200 for MudBlazor CSS
  (`text/css`, 607935 bytes) and JS (`text/javascript`, 65783 bytes). The
  browser network log returned no entries, so these requests do not prove
  browser asset loading. The host and tab were stopped.
- Actual ServerHost was not started: its real composition requires a Redis
  connection string, and safe isolation from inherited configuration, service
  access and Data Protection persistence was not established. Actual MAUI
  hosts were not started because isolated device/application state and
  production-equivalent WebView execution were not established within this
  inspection. These limitations are not evidence of failure or security.
- A subsequent read-only inspection of the existing Debug build outputs found
  MudBlazor.min.css (607935 bytes) and MudBlazor.min.js (65783 bytes) in the
  Windows NativeHost output's wwwroot and in the signed Android APK under
  assets/wwwroot. This establishes packaging presence only, not installation,
  WebView resource loading, execution or device compatibility.
- ServerHost's normal launch profiles use Development and fixed host/ports;
  its cache module requires a configured Redis endpoint. Using a fresh
  isolated Windows account or VM with a controlled environment and
  loopback-only synthetic dependencies may permit further inspection, but
  neither isolation nor a disposable dependency was established here.
  Windows Sandbox's executable was present, but checking whether its optional
  feature was enabled required elevation; no sandbox or device was launched
  and no feature, network setting or existing state was changed. A disposable
  MAUI environment must also isolate OS application and WebView user data.
