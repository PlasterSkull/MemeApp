---
name: memeapp-domain-impl-update
description: Use when applying an approved domain spec delta to existing MemeApp domain code — adds aggregates, operations, or events to already-existing projects without recreating project structure.
---

# MemeApp Domain Implementation Update

Paths beginning with `docs/` or `src/` in this skill are relative to the repository root, not the skill directory. Load the prerequisite skill with the `skill` tool by its exact ID when needed.

## Overview

Given an approved spec delta, apply changes to existing `src/dotnet/Domains/<Name>/` code.

**Prerequisite:** approved spec delta from `memeapp-domain-spec-update`. Do NOT start without one.

No new .csproj, no new slnx project entries — project scaffolding already exists.

For any style questions see `docs/knowledge/code-style/README.md`.

## Change Types

### New Aggregate

Follow all conventions from `memeapp-domain-impl` for files/namespaces/visibility. Steps specific to adding into an existing domain:

1. Create `<NewAggregates>/` folder in Contracts and Core (plural name)
2. Add `Database/Projections/Db<NewAggregate>.cs` (internal)
3. Register `DbSet<<NewAggregate>>` in `<Name>DbContext.cs`
4. Create `<NewAggregate>Module` with `[DependsOn<DatabaseModule>]` (public)
5. Add `[DependsOn<<NewAggregate>Module>]` to root `<Name>Module`

No changes to existing files' namespaces or GlobalUsings.cs.

---

### New Operation on Existing Aggregate

**1. Add to interface** (`Contracts/<Aggregates>/Services/I<Aggregate>BackendService.cs`):

```csharp
// Query:
[ComputeMethod]
Task<ImmutableList<<Aggregate>>> ListBy<Filter>Async(<FilterType> filter, CancellationToken cancellationToken);

// Command:
[CommandHandler]
Task<<Aggregate>> <Verb>Async(<Verb><Aggregate>Command command, CancellationToken cancellationToken);
```

**2. Add command record** if new command (`Contracts/<Aggregates>/Services/Commands/`):

```csharp
public record <Verb><Aggregate>Command(...) : ICommand<<Aggregate>>;
```

**3. Add stub implementation** (`Core/<Aggregates>/<Aggregate>BackendService.cs`):

For queries:
```csharp
public virtual async Task<ImmutableList<<Aggregate>>> ListBy<Filter>Async(<FilterType> filter, CancellationToken cancellationToken)
{
    var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
    await using var __ = dbContext.ConfigureAwait(false);

    // TODO: implement
    throw new NotImplementedException();
}
```

For commands — include `Invalidation.Begin()`:
```csharp
public virtual async Task<<Aggregate>> <Verb>Async(<Verb><Aggregate>Command command, CancellationToken cancellationToken)
{
    var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
    await using var __ = dbContext.ConfigureAwait(false);

    // TODO: implement

    using (Invalidation.Begin())
    {
        _ = ListAsync(default);
    }

    throw new NotImplementedException();
}
```

---

### New or Modified Field on Existing Aggregate

1. Update aggregate model (`Contracts/<Aggregates>/Models/<Aggregate>.cs`) — add/remove/rename record parameter
2. Update related command records if field is set via command
3. Update DB projection (`Core/Database/Projections/Db<Aggregate>.cs`) — matching CLR property
4. Update DbContext configuration if field affects column mapping, constraints, or indexes
5. Update `ToModel()` mapping to reflect the new field
6. Check invalidation — if filter-relevant, existing `[ComputeMethod]` queries may need broader invalidation

> After schema-affecting field changes, an EF migration will be needed. Remind the user.

---

### New Event

<!-- TODO: описать паттерн EventCommand — EnqueueAfterCompletion, INotifyCommand, обработчики -->

---

### Modified Operation

- **Rename**: update interface signature + implementation method signature + all callers within the domain
- **Change return type**: update interface + implementation + command record if needed
- **Add/remove parameter**: update interface + implementation + command record

---

### Removed Operation

- Remove from interface
- Remove implementation method
- Remove command record file if no longer needed
- Remove event file if no longer needed

## Checklist

**New aggregate:**
- [ ] Plural folder name in both Contracts and Core
- [ ] `internal` on implementation and DB projection; `public` on DI module
- [ ] `Db<NewAggregate>.cs` in Projections + DbSet in DbContext
- [ ] `<NewAggregate>Module` with `[DependsOn<DatabaseModule>]`
- [ ] Root `<Name>Module` updated with new `[DependsOn]`
- [ ] No changes to existing namespaces or GlobalUsings.cs

**New operation:**
- [ ] `[ComputeMethod]` or `[CommandHandler]` on interface method
- [ ] Stub implementation is `virtual` + correct context pattern
- [ ] Command operation stub includes `Invalidation.Begin()` with braces
- [ ] New command record in Commands/ if needed

**Field change:**
- [ ] Model + command records updated
- [ ] DB projection updated
- [ ] `ToModel()` mapping updated
- [ ] EF migration reminder if schema changed

**General:**
- [ ] No new .csproj, no new slnx project entries
