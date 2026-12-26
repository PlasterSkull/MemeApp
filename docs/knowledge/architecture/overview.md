# Architecture Overview

For the partially owner-selected (not implemented in full) future architecture see
[target structure and Fusion](target-structure.md). The tree below is a historical
overview, not an authoritative inventory; use the repository and
[cleanup inventory](https://github.com/PlasterSkull/MemeApp/blob/11c9019e226425260a57f9a4b1f4f6d81cb3e7cb/docs/project-cleanup-inventory.md) for the historical comparison, not a current inventory.

## Solution Structure

```
src/dotnet/
  Apps/
    MemeApp.Apps.UI.Core/          ← Blazor/MAUI shared UI host
    MemeApp.Apps.ServerHost/       ← ASP.NET Core server (Aspire)
    MemeApp.Apps.SystemHost/       ← Aspire AppHost
    MemeApp.Apps.ServiceDefaults/  ← Shared Aspire service defaults
  Domains/
    Users/
      MemeApp.Users.Contracts/     ← IUserService, DTOs — no impl deps
      MemeApp.Users.Core/          ← UserService implementations
  Infrastructure/
    MediaStorage/
      MemeApp.Infrastructure.MediaStorage.Contracts/ ← IMediaStorage, StorageKey
      MemeApp.Infrastructure.MediaStorage/           ← S3 signing adapter
  Shared/
    MemeApp.Common/                ← AppModule system, utilities
  Experiments/
    Accounts/                     ← account and mail queue prototypes
    Library/                      ← SQLite library prototype
    PrivateMetadata/              ← experimental metadata contracts
    Sync/                         ← offline replication prototype
```

The experiments are retained for their existing consumers and tests; their
location does not make them production domains or approve a future application
architecture. Several disposable hosts and client prototypes remain under
`Apps/`. See the [historical cleanup inventory](https://github.com/PlasterSkull/MemeApp/blob/11c9019e226425260a57f9a4b1f4f6d81cb3e7cb/docs/project-cleanup-inventory.md) for the baseline comparison.

## Layer Rules

- **Contracts** projects: interfaces + DTOs only. No implementation references.
- **Services** projects: implement Contracts. May reference Infrastructure.
- **Apps** projects: wire up DI, host. Reference everything.
- **Shared**: no domain knowledge. Pure utilities.

## Bounded Context Pattern

Each bounded context under `Core/` has:
- `Contracts/` — public surface (interfaces, DTOs, enums)
- `Services/` — implementations behind those interfaces

Consumer projects reference only `Contracts`. This keeps build graphs clean.

## DI Registration

Each project exposes an `AppModule` subclass. `ModulesKeeper` in `MemeApp.Common` wires them up via topological sort + cycle detection. Modules declare dependencies with `[DependsOn<TOtherModule>]`.

```csharp
public sealed class MyModule : AppModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services.AddSingleton<IFoo, Foo>();
    }
}
```

See `code-style/di-modules.md` for full lifecycle details.

## Package Management

All NuGet versions are centrally managed in `Directory.Packages.props` at repo root.
Do **not** include version numbers in individual `.csproj` files.
Add new packages to `Directory.Packages.props` first, then reference without a version.

MAUI projects are exempt from some centrally managed packages (`NU1009`);
the `.Maui` project name suffix triggers the conditional exclusion already in place.

## Key Libraries

| Library | Purpose |
|---------|---------|
| **ActualLab.Fusion** | Real-time reactive state: computed services, live queries, sessions |
| **MudBlazor** | Material Design UI components for Blazor |
| **FluentValidation** | Input validation |
| **StronglyTypedId** | Compile-time safe entity IDs for domain models |
| **EF Core** | Data access (Infrastructure layer) |
| **AWSSDK.S3 v4** | S3-compatible signing for local SeaweedFS or an external endpoint |
