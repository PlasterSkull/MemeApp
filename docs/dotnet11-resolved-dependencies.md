# Resolved dependency inventory

Snapshot 2026-12-11, Windows x64, SDK 11.0.100; restored with the configured
NuGet sources. This is a focused inventory of actual resolved direct and
transitive packages, not a lockfile or an exhaustive list of every AndroidX
and framework-support package. The complete sanitized package snapshot for
these seven projects, including every AndroidX/support package, is
[`dotnet11-resolved-dependencies.json`](dotnet11-resolved-dependencies.json).
Regenerate it from the repository root after restoring both mobile targets with
`python docs/generate-dotnet11-dependency-inventory.py`. It records package
IDs and resolved versions, not dependency edges or advisory-source status.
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
