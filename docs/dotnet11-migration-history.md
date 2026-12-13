# .NET 11 migration: historical validation and dependencies

> Historical evidence from the 2026-12-11 migration, not a current dependency
> or security audit. Project names, commands, versions and results describe the
> environment at that time; some projects were subsequently removed.
> Original main-tree reports: [migration validation](https://github.com/PlasterSkull/MemeApp/blob/2ae9c01a9fb1caa5ee15f3353f84818ef9ad37b3/docs/dotnet11-migration-validation.md) and [resolved dependencies](https://github.com/PlasterSkull/MemeApp/blob/2ae9c01a9fb1caa5ee15f3353f84818ef9ad37b3/docs/dotnet11-resolved-dependencies.md).

> Historical migration evidence: some projects and commands in this snapshot
> were removed in MA-33; see [the cleanup inventory](project-cleanup-inventory.md).

Baseline: cleanup merge `05d239e`. Local validation used Windows x64, SDK
11.0.100 and runtime 11.0.0, with VS-installed Android 37.2.31 and MAUI
11.0.0 workloads. Runtime servicing is independent of package versions;
install a serviced 11.0.1 or later runtime before deploying a framework-dependent
application. No global SDK or workload changes were made.

## Dependency decisions

- Microsoft ASP.NET, EF Core, SQLite and Extensions direct references were
  aligned at 11.0.1. OpenTelemetry 1.15.3 did not contain three requested
  instrumentation packages; 1.16.0 resolves those exact packages.
- Fusion 12.4.6 was upgraded as a group to 16.2.45 with MessagePack 4.0.0,
  the minimum required by its net11 asset. The former MessagePack 3.1.9
  caused NU1605. Fusion removed `CoarseSystemClock`; the replacement is
  `SystemClock`. Local RPC continues to expose only `json5np`, explicitly
  configured on both peers through the new per-container wire-format API.
  Upstream describes the MessagePack 3-to-4 wire representation as compatible,
  but this does not prove Fusion 12-to-16 RPC, all application contracts or
  persisted payload compatibility. Upgrade server and clients together until
  mixed-version and persisted-payload tests are performed. The local offline
  `ReplicaStore` persists SQLite and `System.Text.Json` payloads rather than
  explicitly calling MessagePack; same-version offline/V2/replication smokes
  passed, but no database produced by Fusion 12 was reopened here. Fusion 16
  changed its default RPC wire format from MemoryPack to MessagePack; local
  RPC deliberately stays on `json5np`. Other hosts using defaults and
  Fusion's operation-log serialization need separate compatibility testing.
- Aspire hosting uses 17.0.0 and the path-based project resource. Service
  discovery and HTTP resilience are separate Microsoft.Extensions packages,
  11.1.0; they do not use Aspire's 17.x version number. The new project model
  changes build orchestration and does not currently support the old watch
  workflow. The system Aspire CLI is 13.3.3; validation used a separate
  17.0.0 tool installed under a temporary directory.
  Until orchestrated watch is supported, standalone alternatives are
  `dotnet watch run --project src/dotnet/Apps/MemeApp.Apps.ServerHost` and
  `dotnet watch run --project src/dotnet/Apps/MemeApp.Local.Server -- --tls-disposable-test-only --root <dedicated-absolute-test-directory>`.
  Stop the matching AppHost resource first and verify ports and configuration.
  This is not equivalent to orchestrated hot reload. `dotnet watch --list`
  enumerated both server projects; a standalone ServerHost watch run reached
  an ephemeral loopback listener and reported hot reload enabled and waiting
  for changes. Applying an edit/reload and standalone Local Server watch
  execution were not tested.
- MAUI's Android and Windows targets use 11; iOS and Mac Catalyst are not
  enabled. The native SQLite bundle/core/provider resolves to 3.0.5 and
  `SQLitePCLRaw.lib.e_sqlite3` to 3.53.3. The Android-only 2.1.14 native AAR
  remains excluded. Inspection of the debug APK found one `libe_sqlite3.so`
  per included ABI (arm64-v8a and x86_64); runtime loading remains unverified.
- `test-impl/ef-shared-transaction` is an isolated, locked net10/EF10 spike;
  its lock and framework intentionally remain a historical experiment, not a
  migrated application dependency. Other explicit mobile/account test TFMs
  now match the migrated app.

The previous `NU1603`, `NU1902` and `NU1904` suppressions were removed.
Baseline restore exposed Identity 10.0.2 (GHSA-47j5-f64q-w7xc), and
transitive MVC NewtonsoftJson 10.0.0 (GHSA-ffhp-5cmr-mj35) and Validation
10.0.0/10.0.2 (GHSA-rqwp-67g9-2w53). After the dependency update,
`dotnet list MemeApp.slnx package --vulnerable --include-transitive
--no-restore` and the same query for Mobile, Local AppHost and Local RPC
Smoke reported no advisories with the feeds available during this run. This
is a snapshot, not a guarantee that every separately restored experiment is
free of advisories. NU1510 remains for three explicit Common abstraction
references; they are retained rather than silently relying on pruning.
See the resolved dependency inventory below for
the inspected direct and important transitive versions.

## Checks and limitations

- Solution build, Local AppHost build, MAUI Windows and Android debug builds
  passed. Actual Windows WebView2 and Android emulator/device execution,
  production publishing and Docker were not checked.
- Aspire 17 started the isolated Local AppHost with a dedicated disposable
  root; its local server resource reached Running/Healthy, and the specific
  AppHost instance was then stopped. This is not a deployment test.
- SystemHost also started under Aspire 17 in isolated mode, with its server
  resource Running/Healthy; only that AppHost instance was then stopped.
- Local RPC, V2 RPC, offline RPC, TLS RPC, media-recovery RPC, deletion
  transport, library, library media V2, accounts, account-mail queue,
  sync-concurrency, replication, gallery-filter, tag-outbox, account isolation,
  account-link, users-model SQLite checks and mobile-routing checks passed locally. The mobile-routing
  check uses fake/synthetic dependencies and is not a device test.
- `Sync.Smoke` failed both before and after the migration on
  `Reconcile pending V1 tag operations before V2 activation or scan` at
  `ReplicaStore.InstallSnapshotV2CoreAsync`; this is an observed baseline
  failure, not evidence of a migration regression.
- Fusion 16 rejects an oversized pre-handshake frame before it reaches the
  application's larger 512 KiB bound. The fragmented-message smoke check
  therefore tests closure on the real RPC endpoint and separately exercises
  the middleware on a draining endpoint. It does not test an oversized
  fragmented message after a successful RPC handshake.
- `Demo.Smoke` in RPC mode requires a separately started demo server; running
  it alone timed out and is not a passing RPC check. Mixed-version clients,
  durable old serialized payloads, real PostgreSQL and full release workflows
  require separate validation.

References: [Fusion changelog](https://fusion.actuallab.net/CHANGELOG),
[Fusion wire formats](https://fusion.actuallab.net/PartR-Serialization),
[MessagePack 4](https://www.nuget.org/packages/MessagePack/4.0.0),
[Aspire 17 migration](https://aspire.dev/integrations/dotnet/migrate-dotnet-project-resource/).

## Resolved dependency inventory

Snapshot 2026-12-11, Windows x64, SDK 11.0.100; restored with the configured
NuGet sources. This is a focused inventory of actual resolved direct and
transitive packages, not a lockfile or an exhaustive list of every AndroidX
and framework-support package. The complete sanitized package snapshot for
these seven projects, including every AndroidX/support package, is
[`dotnet11-resolved-dependencies.json`](dotnet11-resolved-dependencies.json).
The original report suggested regenerating it with
[`generate-dotnet11-dependency-inventory.py`](https://github.com/PlasterSkull/MemeApp/blob/2ae9c01a9fb1caa5ee15f3353f84818ef9ad37b3/docs/generate-dotnet11-dependency-inventory.py).
That historical generator targeted a different set of projects and overwrote
the JSON; it cannot reproduce this snapshot and has been removed from the
current tree. The JSON records package IDs and resolved versions, not
dependency edges or advisory-source status.
Different sources or future restores may resolve differently. Runtime
framework and workload components are separate.

| Project / TFM | Direct resolved | Selected transitive resolved |
|---|---|---|
| Mobile / net11.0-android | Fusion 16.2.45; WebView.Maui 11.0.0; Logging.Debug 11.0.1; Maui.Controls 11.0.0; ILLink.Tasks 11.0.0; SQLitePCLRaw.lib.e_sqlite3.android 2.1.14 (excluded assets) | ActualLab.Core/CommandR/Interception/Rpc 16.2.45; MessagePack 4.0.0; Microsoft.Data.Sqlite 11.0.1; SQLite 3.53.4; SQLitePCLRaw bundle/config/core/provider 3.0.5 and native lib 3.53.3; Xamarin.AndroidX.Core 1.19.0.1; Lifecycle 2.11.0.1; Kotlin.StdLib 2.4.0.1; PlasterSkull.Framework.Core 0.1.0; System.Reactive 7.0.0 |
| Mobile / net11.0-windows10.0.19041.0 | Fusion 16.2.45; WebView.Maui 11.0.0; Logging.Debug 11.0.1; Maui.Controls 11.0.0 | Same Fusion, MessagePack, SQLite and PlasterSkull versions as Android; WebView2 1.0.4258.31; WindowsAppSDK 2.5.1; Windows SDK BuildTools 10.0.28000.2705 |
| Local AppHost / net11.0 | Aspire.Hosting.AppHost 17.0.0; Aspire.Hosting.Dotnet 17.0.0 | Aspire.Hosting 17.0.0; KubernetesClient 19.0.2; Grpc 2.83.0; OpenTelemetry 1.18.0; StreamJsonRpc 2.25.29; MessagePack **2.5.307**; Microsoft.Extensions.Hosting 11.0.0 |
| ServerHost / net11.0 | Microsoft.AspNetCore.App.Internal.Assets 11.0.0; Microsoft.Data.Sqlite 11.0.1; SQLitePCLRaw.lib.e_sqlite3 3.53.3 | Fusion family 16.2.45; MessagePack 4.0.0; MemoryPack.Core 1.21.4; EF Core and Relational 11.0.0; Npgsql and Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0; Http.Resilience and ServiceDiscovery 11.1.0; OpenTelemetry 1.16.0; AWSSDK.S3/Core 3.7.0; PlasterSkull.Framework.Core 0.1.0 |
| Local Server / net11.0 | Fusion.Server 16.2.45; EFCore.Sqlite 11.0.1; SQLitePCLRaw.lib.e_sqlite3 3.53.3; ProtectedData 11.0.1 | Fusion/Rpc family 16.2.45; MessagePack 4.0.0; Identity.EntityFrameworkCore, EFCore and Sqlite.Core 11.0.1; SQLite 3.53.4 and SQLitePCLRaw 3.0.5 |

AppHost is a separate process and resolves MessagePack 2.5.307 for its own
hosting/StreamJsonRpc graph; application processes resolve 4.0.0. Do not mix
the assemblies in one process. Aspire's transitive Microsoft.Extensions and
some ServerHost transitive EF packages resolve 11.0.0 rather than 11.0.1:
direct versions on a different project do not pin the entire graph.

After each project was restored, `dotnet list <project> package --vulnerable
--include-transitive --no-restore --format json` reported zero advisories for
Mobile, both AppHosts, ServerHost, Local Server, Local RPC smoke and users-model.
The source metadata was available during this check. This does not cover every
separate experiment, every runtime, or vulnerabilities not in the feed.
For the complete graph, including every AndroidX package, run `dotnet list
<project> package --include-transitive --no-restore --format json`; project
paths in that output can identify the local checkout and should be sanitized
before publication.
