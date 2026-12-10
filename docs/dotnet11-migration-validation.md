# .NET 11 migration validation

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
  mixed-version and persisted-payload tests are performed.
- Aspire hosting uses 17.0.0 and the path-based project resource. Service
  discovery and HTTP resilience are separate Microsoft.Extensions packages,
  11.1.0; they do not use Aspire's 17.x version number. The new project model
  changes build orchestration and does not currently support the old watch
  workflow. The system Aspire CLI is 13.3.3; validation used a separate
  17.0.0 tool installed under a temporary directory.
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
Inventory the resolved graph with `dotnet list <project-or-solution> package
--include-transitive --no-restore` after restore.

## Checks and limitations

- Solution build, Local AppHost build, MAUI Windows and Android debug builds
  passed. Actual Windows WebView2 and Android emulator/device execution,
  production publishing and the SystemHost orchestration were not checked.
- Aspire 17 started the isolated Local AppHost with a dedicated disposable
  root; its local server resource reached Running/Healthy, and the specific
  AppHost instance was then stopped. This is not a deployment test.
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
  therefore exercises that independent middleware on a test-only draining
  WebSocket endpoint instead of assuming the Fusion endpoint reads it all.
- `Demo.Smoke` in RPC mode requires a separately started demo server; running
  it alone timed out and is not a passing RPC check. Mixed-version clients,
  durable old serialized payloads, real PostgreSQL and full release workflows
  require separate validation.

References: [Fusion changelog](https://fusion.actuallab.net/CHANGELOG),
[Fusion wire formats](https://fusion.actuallab.net/PartR-Serialization),
[MessagePack 4](https://www.nuget.org/packages/MessagePack/4.0.0),
[Aspire 17 migration](https://aspire.dev/integrations/dotnet/migrate-dotnet-project-resource/).
