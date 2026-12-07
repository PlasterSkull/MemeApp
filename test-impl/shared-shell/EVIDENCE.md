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

Historical limitation at f4ace23: neither Windows MAUI nor Android app was launched, and the prototype was inadvertently disconnected. The corrective evidence below supersedes the former routing behavior.

The browser tooling generated `.playwright-mcp/` artifacts in the original `MA-13` workspace despite all project work taking place in the independent clone. They were not removed or overwritten; the coordinator should decide safe cleanup. The dirty `sculpin` worktree was not edited.

## Independent-review correction

Starting commit `f4ace23f06df1a1f96bddf83d29dfd3117851256`: MAUI again mounts its own `Routes` in `LocalMediaWebView` and registers the loopback Fusion `IDemoLibrary` client. Its `/` is the pre-existing demo, `/prototype` is the explicitly unsafe offline test, and `/shared` opts into the shared Home and AppLayout with a return link. The existing navigation menu links the prototype and shared page. The shared web router remains isolated: web `/` and `/not-found` are supported; `/prototype` is not published by web. Other pre-existing mobile routes such as `/counter` and `/weather` are unchanged. Prototype import, gallery, tags, replica, sync, clipboard and journal code was preserved, not certified as secure or end-to-end tested.

- `dotnet build src/dotnet/Apps/MemeApp.Apps.ServerHost/MemeApp.Apps.ServerHost.csproj --nologo`: passed.
- `dotnet build src/dotnet/Apps/MemeApp.Apps.Mobile/MemeApp.Apps.Mobile.csproj -p:DemoWindowsOnly=true --nologo`: passed. `dotnet build ... -f net10.0-android --nologo`: passed.
- A later Android build run concurrently with the Windows-only test restore failed with `NETSDK1005` because the builds shared `obj/project.assets.json`; the same Android command passed when rerun separately. Do not run these restores concurrently.
- `dotnet run --project test-impl/mobile-routing/MobileRouting.Checks.csproj -p:DemoWindowsOnly=true`: Windows .NET process with the compiled production mobile router and pages, Blazor `HtmlRenderer`, synthetic navigation and fake `IDemoLibrary`: rendered `/`, navigated `/prototype`, `/shared`, and back to `/`. It resolves the production Fusion registration without calling it, checks the XAML root and media provider override, and checks registered synthetic file bytes and revocation. This is not a MAUI WebView or device test, nor does it test import, network, sync, clipboard or journal interactions.
- Isolated development web host `dotnet bin/Debug/net10.0/MemeApp.Apps.ServerHost.dll --urls http://127.0.0.1:63087`, owned process stopped afterward; `dotnet run --project test-impl/shared-shell/SharedShell.Checks.csproj -- http://127.0.0.1:63087/` passed repeat HTTP checks and synthetic scoped services. The first automated launch attempt failed to start; the explicit launch succeeded. HTTP checks do not prove interactive browser navigation.
- `npx.cmd --no-install openspec validate client-shared-shell --strict`: passed after `npm.cmd ci --ignore-scripts --no-audit --no-fund` in this clone (no prior node_modules).

MAUI runtime/device navigation, actual WebView media interception and platform clipboard remain **skipped**: the installed Windows app would connect on startup to the fixed loopback demo endpoint and could reach an existing local service/data; no isolated MAUI app profile and endpoint were established. Android emulator/device was not established either. No real data, real account, old unsafe UI harness, or live prototype services were used. A controlled disposable device/profile and isolated mock endpoints are still required for end-to-end verification.
