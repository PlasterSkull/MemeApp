# MA-13 shared-shell verification

Base: `29bd7158dcd91c23abff24173cb2aacd2bc33c4a` (remote integration ref checked with GitHub API). The independent clone uses `feature/MA-13`. Obtain the head SHA with `git rev-parse HEAD`; a commit cannot contain its own hash. Independent review is still required.

On Windows, .NET SDK 11.0.100:

- `dotnet build src/dotnet/Apps/MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj --nologo`: passed, no warnings.
- `dotnet build src/dotnet/Apps/MemeApp.Apps.Mobile/MemeApp.Apps.Mobile.csproj -p:DemoWindowsOnly=true --nologo`: passed, no warnings, after fixing a pre-existing 10.0.0 direct logging dependency downgrade exposed by the UI.Core reference.
- `dotnet build src/dotnet/Apps/MemeApp.Apps.Mobile/MemeApp.Apps.Mobile.csproj -f net10.0-android --nologo`: passed, no warnings.
- Owned development host started with working directory `src/dotnet/Apps/MemeApp.Apps.ServerHost`, `ASPNETCORE_ENVIRONMENT=Development`, and `dotnet bin/Debug/net10.0/MemeApp.Apps.ServerHost.dll --urls http://127.0.0.1:61824`. Port selected by binding an ephemeral loopback listener first; the owned PID was verified and stopped afterwards. The development server logged that HTTPS redirect port was unavailable; it was loopback HTTP only.
- `dotnet run --project test-impl/shared-shell/SharedShell.Checks.csproj -- http://127.0.0.1:61824/`: passed route-attribute inventory, isolated synthetic DI scopes, synthetic false/exception browser adapters, twice direct HTTP GET `/` and `/not-found`, and 404 for `/private`, `/prototype`, `/api/private`, `/no-such-route`. No actual browser launch, registration, account, private data, or session.
- Isolated Playwright browser: `/` and `/not-found` rendered the shared home/not-found contents and each still rendered after `location.reload()`. Direct `/private` returned 404. Home resource timing showed only loopback-origin resources. Development browser console showed a missing development hot-reload settings file and favicon; the latter was subsequently addressed by a local data favicon and the host rebuilt. This is not a production browser or complete network-security audit.
- Inspected host endpoint mapping: the change adds only shared Razor assembly discovery; it adds no private API mapping or registration. This does not establish server authorization.

Limitations: neither Windows MAUI nor Android app was launched; Android emulator/device route, runtime asset and external browser behavior are not tested. Scoped isolation is demonstrated using synthetic fixtures, not two actual circuits, account switching or MAUI WebView scopes; no per-user state exists in this shell. Browser-launch adapter is only an interface plus failure wrapper exercised by fakes; no platform adapter, configured URL, UI button, or real handoff exists. No session/auth/offline claims. Prototype source/data are retained but no longer routed from the MAUI shell.

The browser tooling generated `.playwright-mcp/` artifacts in the original `MA-13` workspace despite all project work taking place in the independent clone. They were not removed or overwritten; the coordinator should decide safe cleanup. The dirty `sculpin` worktree was not edited.
