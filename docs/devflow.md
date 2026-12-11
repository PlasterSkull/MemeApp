# NativeHost DevFlow (experimental)

DevFlow is an experimental development diagnostic with powerful read/write access
to the app, its UI, and potentially its storage. Do not use it with private data,
on untrusted devices or networks, or where other local users/processes are not
trusted. Loopback is not an authentication boundary between local processes.
Do not expose or forward diagnostic endpoints to a network, disable TLS, change
firewalls, or commit screenshots, logs, URLs, credentials, or device data.

## Versions and scope

The actual `src/dotnet/Apps/MemeApp.Apps.NativeHost` opts in only with
`Configuration=Debug` **and** `EnableMauiDevFlow=true`. Release does not
reference either DevFlow package even when the property is true. This is separate
from the existing Debug-only `AddBlazorWebViewDeveloperTools` registration.
Agent and Blazor are pinned to `0.1.0-preview.16.26607.2`; use the matching
`Microsoft.Maui.Cli` version. NuGet metadata for this exact set points to
[`a56049122f2c0adbb3d1867bfccfd0858a66a188`](https://github.com/dotnet/maui-labs/tree/a56049122f2c0adbb3d1867bfccfd0858a66a188).
Its Windows and Android .NET 11 assets require MAUI 11.0.0 or later. This does
not guarantee compatibility with future previews. Microsoft's
[overview](https://learn.microsoft.com/en-us/dotnet/maui/developer-tools/devflow/?view=net-maui-11.0)
labels Windows and Android support in progress.

In the pinned source the agent binds IPv4 loopback; the code explicitly disables
DevFlow's default file logging and HTTP network interception. The CDP bridge is
also development-only. Other tools and the app can still log sensitive data;
the agent has powerful inspection and mutation APIs. Do not infer safety from
the absence of a remote listener, or enable this build in an untrusted local
environment. A broker, if running, receives app identity information and can
assign a different port; it is shared state. Do not stop or replace a broker
or forward owned by another user or process.

## Local setup

Prerequisites: .NET SDK 11 with the relevant MAUI workload and platform SDK.
Install the matching CLI in a **new workspace-local directory** rather than
changing global tools. The following path is ignored by Git; reinstalling
`node_modules` may remove it:

```powershell
$toolDir = "./node_modules/.tools/maui-devflow"
dotnet tool install Microsoft.Maui.Cli --version 0.1.0-preview.16.26607.2 --tool-path $toolDir
```

The CLI can start a shared broker and write state in the user profile. Check
ownership and conflicts before use; `--agent-port` allows selecting a known
agent instead of relying on discovery. Consult the current CLI help before
running commands. Never execute `broker stop` against an unknown broker.

For example, build the Windows target with explicit opt-in:

```powershell
dotnet build src/dotnet/Apps/MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj -c Debug -p:NativeWindowsOnly=true -p:EnableMauiDevFlow=true
```

Launch the resulting app only with isolated, non-sensitive test data. After
verifying the listener belongs to that app and is loopback-only, use its actual
port; 9223 is just a fallback, not a guaranteed port:

```powershell
$maui = Join-Path $toolDir 'maui.exe'
$port = 9223 # replace with the verified port
$screenshot = Join-Path $env:TEMP ("memeapp-devflow-" + [guid]::NewGuid() + ".png")
& $maui devflow agent status --agent-host 127.0.0.1 --agent-port $port
& $maui devflow ui tree --agent-host 127.0.0.1 --agent-port $port
& $maui devflow ui screenshot --output $screenshot --agent-host 127.0.0.1 --agent-port $port
& $maui devflow webview status --agent-host 127.0.0.1 --agent-port $port
& $maui devflow webview Runtime evaluate "1+1" --agent-host 127.0.0.1 --agent-port $port
```

Screenshots can capture private content. Use a new protected path and inspect
only your own test app. Stop only processes you started. For Android, verify the
specific emulator and package are yours and that installation will not overwrite
an existing app. Review both existing ADB forward and reverse mappings before
adding any; use device-specific mappings and remove only mappings you created.
The [Android setup](https://learn.microsoft.com/en-us/dotnet/maui/developer-tools/devflow/setup-android)
describes reverse mappings for agent traffic, whereas the pinned upstream
[setup](https://github.com/dotnet/maui-labs/blob/a56049122f2c0adbb3d1867bfccfd0858a66a188/docs/DevFlow/setup-guides/android-setup.md)
also distinguishes host-to-device forward traffic. Neither direction is
validated here; do not blindly overwrite existing mappings.

The Learn [Blazor CDP example](https://learn.microsoft.com/en-us/dotnet/maui/developer-tools/devflow/blazor-cdp)
currently omits the actual registration call. In the pinned package the
registration is `AddMauiBlazorDevFlowTools`; the CLI uses `webview` commands,
not the page's bare `maui devflow cdp` example. The overview's `MAUI tree`
example likewise differs from this CLI's `ui tree`. For the pinned bridge,
no separate WebView2 remote-debugging port was needed in the Windows test below;
do not enable an additional port just to follow the platform setup page.

## Evidence and limits (2026-12-11)

- SDK 11.0.100, Windows MAUI workload 11.0.0 and Android workload 37.2.31.
  Debug with opt-in built successfully for Windows and Android. Builds emitted
  existing `NU1510` warnings in `MemeApp.Common`.
- Windows: direct launch of the actual Debug NativeHost with a fresh WebView2
  user-data directory, no broker listening, and no existing app process.
  The agent listener belonged to the launched PID on loopback port 9223.
  Matching CLI `agent status` and `ui tree` returned success; app screenshot
  created a nonempty PNG; `webview status` reported CDP ready and
  `Runtime evaluate "1+1"` returned `2`. Only the test process was stopped.
- Android: initially ADB reported no devices. A follow-up used a newly created
  isolated API 36 Google Play x86_64 AVD with its AVD and Android user directories
  in a unique temporary directory and verified the app package was absent before
  deployment. With the actual Debug NativeHost launched through Aspire, the
  agent listened on the emulator's loopback port 9223; a newly allocated ADB
  host forward reached it. Matching CLI agent status, UI tree, screenshot, CDP
  status and `Runtime evaluate "1+1"` succeeded; the screenshot was a nonempty
  PNG. Only the test's own forward was removed and its emulator was stopped.
  Other platforms were not tested.
- Release Windows and Android built successfully even with opt-in set. Each
  restore's `project.assets.json` contained no `Microsoft.Maui.DevFlow` library;
  no DevFlow/Chobitsu-named files appeared in the respective Release output,
  and Android APK/AAB entry names contained none. This is build/package evidence,
  not a runtime network audit or proof about arbitrary externally supplied flags.
- A follow-up started this workspace's AppHost with `aspire start --isolated`,
  `EnableMauiDevFlow=true`, and the temporary Android directories. Its Android
  and Windows resources were started individually; each reported Healthy, and
  actual DevFlow CDP evaluation returned `2` on both. Resource health alone
  does not establish app functionality. The Android package was installed only
  in the new test AVD, not into the user's existing AVD; the isolated AppHost
  and test emulator were stopped. Native-backend communication was not tested.
  The earlier Aspire report is separate evidence, not proof of this test.

Release build commands used (the assets file is overwritten by each restore,
so inspect it immediately after each command):

```powershell
$project = "src/dotnet/Apps/MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj"
dotnet build $project -c Release -p:EnableMauiDevFlow=true -p:NativeWindowsOnly=true
dotnet build $project -c Release -f net11.0-android -p:EnableMauiDevFlow=true
```

Run the MSBuild gating regression check with:

```powershell
node tests/native-devflow-gating.mjs
```

This evaluates the project configuration; it does not replace Release build,
package inspection, or a platform runtime test.
