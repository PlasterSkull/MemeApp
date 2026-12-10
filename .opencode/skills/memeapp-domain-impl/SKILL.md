---
name: memeapp-domain-impl
description: Use when implementing a MemeApp domain from an approved domain spec — creates project structure, csproj files, interfaces with CommandHandler, event commands, DB projections, and DI modules following MemeApp conventions.
---

# MemeApp Domain Implementation

Paths beginning with `docs/` or `src/`, and root files such as `MemeApp.slnx`, are relative to the repository root. Load the prerequisite skill with the `skill` tool by its exact ID when needed.

## Overview

Given an approved domain spec, create the full `src/dotnet/Domains/<Name>/` structure.

**Prerequisite:** approved spec from `memeapp-domain-spec`. Do NOT start without one.

For any style questions not covered here, see `docs/knowledge/code-style/README.md`.

## Project Structure

Aggregate folders inside projects are **plural** (e.g., `Memes/`, `Tags/`, not `Meme/`, `Tag/`).

```
src/dotnet/Domains/<Name>/
├── MemeApp.<Name>.Contracts/
│   ├── MemeApp.<Name>.Contracts.csproj
│   ├── GlobalUsings.cs
│   ├── <PrimaryAggregates>/
│   │   ├── Models/
│   │   │   ├── <PrimaryAggregate>.cs
│   │   │   └── <PrimaryAggregate>Id.cs
│   │   └── Services/
│   │       ├── I<PrimaryAggregate>BackendService.cs
│   │       ├── Commands/
│   │       │   ├── Add<PrimaryAggregate>Command.cs
│   │       │   ├── Update<PrimaryAggregate>Command.cs
│   │       │   └── Delete<PrimaryAggregate>Command.cs
│   │       ├── Queries/       (optional)
│   │       └── Events/        (optional)
│   │           └── <PrimaryAggregate>AddedEvent.cs
│   └── <RelatedAggregates>/
│       ├── Models/
│       └── Services/
│           ├── I<RelatedAggregate>BackendService.cs
│           ├── Commands/
│           └── Events/        (optional)
│
└── MemeApp.<Name>.Core/
    ├── MemeApp.<Name>.Core.csproj
    ├── GlobalUsings.cs
    ├── Database/
    │   ├── Context/
    │   │   ├── <Name>DbContext.cs          (internal)
    │   │   ├── <Name>DbContextMigrator.cs  (internal)
    │   │   └── <Name>DbContextSettings.cs  (internal)
    │   ├── Projections/
    │   │   ├── Db<PrimaryAggregate>.cs     (internal)
    │   │   ├── Db<RelatedAggregate>.cs     (internal)
    │   │   └── Db<Left><Right>.cs          (internal, join table per many-to-many)
    │   ├── Extensions/    (optional, internal)
    │   ├── Seed/          (optional, internal)
    │   └── DatabaseModule.cs               (public — DI module)
    ├── <PrimaryAggregates>/
    │   ├── <PrimaryAggregate>BackendService.cs  (internal)
    │   └── <PrimaryAggregate>Module.cs          (public — DI module)
    ├── <RelatedAggregates>/
    │   ├── <RelatedAggregate>BackendService.cs  (internal)
    │   └── <RelatedAggregate>Module.cs          (public — DI module)
    └── <Name>Module.cs                          (public — DI module)
```

## Namespaces

Single flat namespace per project — no sub-namespaces per aggregate or folder:

```csharp
// All files in MemeApp.<Name>.Contracts:
namespace MemeApp.<Name>.Contracts;

// All files in MemeApp.<Name>.Core:
namespace MemeApp.<Name>.Core;
```

## GlobalUsings.cs

**Contracts** — place in project root of `MemeApp.<Name>.Contracts`:

```csharp
// Contracts/GlobalUsings.cs
global using ActualLab.CommandR;
global using ActualLab.CommandR.Configuration;
global using ActualLab.Fusion;
global using ActualLab.Rpc;
global using MemeApp.Common;
global using PlasterSkull.Framework.Core;
```

**Core** — place in project root of `MemeApp.<Name>.Core`:

```csharp
// Core/GlobalUsings.cs
global using System.Collections.Immutable;
global using ActualLab.Fusion;
global using Microsoft.EntityFrameworkCore;
global using MemeApp.<Name>.Contracts;
```

## .csproj Files

**Contracts** — references `MemeApp.Common` (brings in Fusion transitively):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\..\..\Shared\MemeApp.Common\MemeApp.Common.csproj" />
  </ItemGroup>
</Project>
```

**Core** — generators with `PrivateAssets="all"`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="ActualLab.Generators" PrivateAssets="all" />
    <PackageReference Include="MemoryPack.Generator" PrivateAssets="all" />
    <PackageReference Include="ActualLab.Fusion.EntityFramework.Npgsql" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\MemeApp.<Name>.Contracts\MemeApp.<Name>.Contracts.csproj" />
  </ItemGroup>
</Project>
```

> If `MemoryPack.Generator` is missing from `Directory.Packages.props`, add it there first.

## MemeApp.slnx Entry

```xml
<Folder Name="/src/dotnet/Domains/<Name>/">
  <Project Path="src/dotnet/Domains/<Name>/MemeApp.<Name>.Contracts/MemeApp.<Name>.Contracts.csproj" />
  <Project Path="src/dotnet/Domains/<Name>/MemeApp.<Name>.Core/MemeApp.<Name>.Core.csproj" />
</Folder>
```

Also add knowledge folder entry:

```xml
<Folder Name="/docs/knowledge/project/domains/<name>/">
  <File Path="docs/knowledge/project/domains/<name>/README.md" />
</Folder>
```

## Knowledge Update

Add to `docs/knowledge/project/README.md`:

```markdown
| [domains/<name>/README.md](domains/<name>/README.md) | <Name> domain spec — aggregates, operations |
```

## Key Naming Rules

Domain-specific naming (general rules in `code-style/naming.md`):

| Artifact | Pattern | Example |
|----------|---------|---------|
| Domain folder | PascalCase plural noun | `Memes` |
| Aggregate subfolder | PascalCase plural noun | `Memes/`, `Tags/` |
| Project | `MemeApp.<Name>.Contracts` / `.Core` | `MemeApp.Memes.Contracts` |
| Interface | `I<Aggregate>BackendService` | `IMemeBackendService` |
| Implementation | `<Aggregate>BackendService` (internal) | `MemeBackendService` |
| DB projection | `Db<Aggregate>` (internal) | `DbMeme` |
| Join table | `Db<Left><Right>` (internal) | `DbMemeTag` |
| DbContext | `<Name>DbContext` (internal) | `MemesDbContext` |
| Database DI module | `DatabaseModule` (public) | `DatabaseModule` |
| Aggregate DI module | `<Aggregate>Module` (public) | `MemeModule` |
| Root DI module | `<Name>Module` (public) | `MemesModule` |

## Aggregate Model + ID

```csharp
namespace MemeApp.<Name>.Contracts;

public record <Aggregate>(
    <Aggregate>Id Id,
    string? Title,
    DateTime CreatedAt);

[StronglyTypedId(Template.<X>)]  // Template from spec: Guid / Long / Int / String
public readonly partial struct <Aggregate>Id
{
    public bool IsNone => this == Empty;
}
```

## Commands

```csharp
namespace MemeApp.<Name>.Contracts;

public record Add<Aggregate>Command(string? Title) : ICommand<<Aggregate>>;
public record Update<Aggregate>Command(<Aggregate>Id Id, string? Title) : ICommand<<Aggregate>>;
public record Delete<Aggregate>Command(<Aggregate>Id Id) : ICommand;
```

## EventCommand

```csharp
namespace MemeApp.<Name>.Contracts;

public record <Aggregate>AddedEvent(<Aggregate>Id Id) : EventCommand, INotifyCommand;
```

Raised inside command handlers via `EnqueueAfterCompletion()` — fires after transaction commits.

## Interface Contract

`[CommandHandler]` goes on the interface, not the implementation:

```csharp
namespace MemeApp.<Name>.Contracts;

public interface I<Aggregate>BackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<<Aggregate>?> GetAsync(<Aggregate>Id id, CancellationToken cancellationToken);

    [ComputeMethod]
    Task<ImmutableList<<Aggregate>>> ListAsync(CancellationToken cancellationToken);

    [CommandHandler]
    Task<<Aggregate>> AddAsync(Add<Aggregate>Command command, CancellationToken cancellationToken);

    [CommandHandler]
    Task<<Aggregate>> UpdateAsync(Update<Aggregate>Command command, CancellationToken cancellationToken);

    [CommandHandler]
    Task DeleteAsync(Delete<Aggregate>Command command, CancellationToken cancellationToken);
}
```

## Implementation

All methods `virtual`. Service implementations `internal`.
Inherit `DbServiceBase<<Name>DbContext>` from `ActualLab.Fusion.EntityFramework`.
Two-line context pattern: first line awaits creation with `ConfigureAwait(false)`, second line ensures disposal also runs without sync context:

```csharp
namespace MemeApp.<Name>.Core;

internal class <Aggregate>BackendService(IDbContextFactory<<Name>DbContext> _dbFactory)
    : DbServiceBase<<Name>DbContext>(_dbFactory), I<Aggregate>BackendService
{
    public virtual async Task<<Aggregate>?> GetAsync(<Aggregate>Id id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.<Aggregates>.FindAsync([id.Value], cancellationToken).ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<ImmutableList<<Aggregate>>> ListAsync(CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entities = await dbContext.<Aggregates>.ToListAsync(cancellationToken).ConfigureAwait(false);
        return entities.Select(entity => entity.ToModel()).ToImmutableList();
    }

    public virtual async Task<<Aggregate>> AddAsync(Add<Aggregate>Command command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = new Db<Aggregate> { Id = <Aggregate>Id.New().Value };
        dbContext.<Aggregates>.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        new <Aggregate>AddedEvent(new <Aggregate>Id(entity.Id)).EnqueueAfterCompletion();

        using (Invalidation.Begin())
        {
            _ = ListAsync(default);
        }

        return entity.ToModel();
    }

    public virtual async Task DeleteAsync(Delete<Aggregate>Command command, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        await dbContext.<Aggregates>
            .Where(entity => entity.Id == command.Id.Value)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

        using (Invalidation.Begin())
        {
            _ = GetAsync(command.Id, default);
            _ = ListAsync(default);
        }
    }
}
```

## DB Projection

```csharp
namespace MemeApp.<Name>.Core;

internal class Db<Aggregate>
{
    public Guid Id { get; set; }
    // flat CLR types only — no domain records/value objects
    // configure navigation properties and relations in DbContext
}
```

## DI Modules

DI modules are always `public`. All other Core types are `internal`.

```csharp
namespace MemeApp.<Name>.Core;

// Database/DatabaseModule.cs
public class DatabaseModule : AppModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services.AddDbContextFactory<<Name>DbContext>(options =>
            options.UseNpgsql(/* from settings */));
    }
}

// <Aggregates>/<Aggregate>Module.cs
[DependsOn<DatabaseModule>]
public class <Aggregate>Module : AppModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.FusionBuilder.AddServer<I<Aggregate>BackendService, <Aggregate>BackendService>();
    }
}

// <Name>Module.cs  (root)
[DependsOn<<PrimaryAggregate>Module>]
[DependsOn<<RelatedAggregate>Module>]
public class <Name>Module : AppModule { }
```

## Checklist

**Scaffolding:**
- [ ] `.csproj` created: Contracts (Common ref) + Core (generators + Fusion.EF.Npgsql + Contracts ref)
- [ ] `MemoryPack.Generator` in `Directory.Packages.props` if not present
- [ ] `GlobalUsings.cs` in Contracts root
- [ ] `GlobalUsings.cs` in Core root
- [ ] Projects added to `MemeApp.slnx` + knowledge folder entry
- [ ] `project/README.md` updated with domain spec link

**Namespaces & visibility:**
- [ ] All Contracts files: `namespace MemeApp.<Name>.Contracts;`
- [ ] All Core files: `namespace MemeApp.<Name>.Core;`
- [ ] Aggregate subfolders plural (`Memes/`, not `Meme/`)
- [ ] Service implementations: `internal class`
- [ ] DB projections and DbContext: `internal class`
- [ ] DI modules: `public class`

**Contracts:**
- [ ] Aggregate IDs: `[StronglyTypedId(Template.<X>)] readonly partial struct`, template matches spec (Guid/Long/Int/String), with `IsNone`
- [ ] Each interface: `: IComputeService, IBackendService`
- [ ] `[CommandHandler]` on interface methods (not implementation)
- [ ] Commands: typed records implementing `ICommand<T>` or `ICommand`
- [ ] Events: `EventCommand, INotifyCommand` — only if spec lists them

**Core:**
- [ ] Services inherit `DbServiceBase<<Name>DbContext>(_dbFactory)`
- [ ] All methods `virtual`
- [ ] Context: two-line pattern (`var dbContext = await ... .ConfigureAwait(false); await using var __ = dbContext.ConfigureAwait(false);`)
- [ ] `ConfigureAwait(false)` on every other `await` in service methods
- [ ] `Invalidation.Begin()` with braces in every mutation
- [ ] `context.FusionBuilder.AddServer<>()` in aggregate modules (backend services)
- [ ] `<Aggregate>Module`: `[DependsOn<DatabaseModule>]`
- [ ] `<Name>Module`: depends on all aggregate modules
