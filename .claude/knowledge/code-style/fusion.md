# Fusion Coding Patterns

See also: `.claude/knowledge/architecture/fusion.md` for conceptual overview.

---

## Service Interface

Interface inherits `IComputeService` first, then `IBackendService`. One base per line:

```csharp
public interface IMemeBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<Meme?> GetAsync(MemeId id, CancellationToken cancellationToken);

    [ComputeMethod]
    Task<ImmutableList<Meme>> ListAsync(CancellationToken cancellationToken);

    [CommandHandler]
    Task<Meme> AddAsync(AddMemeCommand command, CancellationToken cancellationToken);

    [CommandHandler]
    Task DeleteAsync(DeleteMemeCommand command, CancellationToken cancellationToken);
}
```

Rules:
- `IComputeService` before `IBackendService` — always this order
- `[ComputeMethod]` on reactive query methods
- `[CommandHandler]` on mutation methods — on the **interface**, not implementation
- Return `Task<T>` — never `ValueTask`, never plain `T`
- `CancellationToken cancellationToken` always last — **no `= default`**

---

## Service Implementation

Class inherits `DbServiceBase<TDbContext>` first, then the interface. One base per line:

```csharp
public class MemeBackendService(IServiceProvider _serviceProvider)
    : DbServiceBase<MemesDbContext>(_serviceProvider)
    , IMemeBackendService
{
    public virtual async Task<Meme?> GetAsync(MemeId id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Memes.FindAsync([id.Value], cancellationToken).ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<ImmutableList<Meme>> ListAsync(CancellationToken cancellationToken)
    {
        var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entities = await dbContext.Memes.ToListAsync(cancellationToken).ConfigureAwait(false);
        return entities.Select(entity => entity.ToModel()).ToImmutableList();
    }
}
```

Rules:
- `DbServiceBase<TDbContext>` before interface — always this order
- Primary constructor takes `IServiceProvider _serviceProvider`, passed to base
- All methods `virtual` — both `[ComputeMethod]` and `[CommandHandler]`
- DbContext via `DbHub.CreateDbContext(ct)` — not `IDbContextFactory`
- Always `await using var __ = dbContext.ConfigureAwait(false)` immediately after creation
- `ConfigureAwait(false)` on every await

---

## Invalidation

```csharp
public virtual async Task DeleteAsync(DeleteMemeCommand command, CancellationToken cancellationToken)
{
    var dbContext = await DbHub.CreateDbContext(cancellationToken).ConfigureAwait(false);
    await using var __ = dbContext.ConfigureAwait(false);

    await dbContext.Memes
        .Where(entity => entity.Id == command.Id.Value)
        .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

    using (Invalidation.Begin())
    {
        _ = GetAsync(command.Id, default);
        _ = ListAsync(default);
    }
}
```

Rules:
- `Invalidation.Begin()` — not `Computed.Invalidate()`
- Inside `Invalidation.Begin()` pass `default` for `CancellationToken`
- Calls inside `Invalidation.Begin()` are synchronous no-ops — only mark cache stale

---

## Service Registration

```csharp
context.FusionBuilder.AddService<IMemeBackendService, MemeBackendService>();
```

---

## Session / Auth

When result depends on the caller, pass `Session` as first parameter:

```csharp
public interface IMemeBackendService
    : IComputeService
    , IBackendService
{
    [ComputeMethod]
    Task<ImmutableList<Meme>> GetMyMemesAsync(
        Session session,
        CancellationToken cancellationToken);
}
```

Rules:
- `Session` before all other params, before `CancellationToken`
- Never store `Session` in a field — always pass through call chain
- `.Require()` throws if not authenticated
- `.Require(User.MustBeAuthenticated)` also checks auth status

---

## Blazor Component (state)

> TODO: Fill in when Blazor UI work begins. See `blazor-ui.md`.
