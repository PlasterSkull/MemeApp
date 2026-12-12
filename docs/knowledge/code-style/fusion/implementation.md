# Fusion Service Implementation

## Generic service (no DB)

Class inherits interface only. One base per line:

```csharp
public class SomeBackendService(IDependency _dependency)
    : ISomeBackendService
{
    public virtual async Task<Something?> GetAsync(SomethingId id, CancellationToken cancellationToken)
    {
        return await _dependency
            .FindAsync(id.Value, cancellationToken)
            .ConfigureAwait(false);
    }

    public virtual async Task<ImmutableList<Something>> ListAsync(CancellationToken cancellationToken)
    {
        var items = await _dependency
            .GetAllAsync(cancellationToken)
            .ConfigureAwait(false);
        return items
            .Select(item => item.ToModel())
            .ToImmutableList();
    }
}
```

Rules:
- All methods `virtual` — both `[ComputeMethod]` and `[CommandHandler]`
- `ConfigureAwait(false)` on every await

---

## DB-backed service (EF Core)

Class inherits `DbServiceBase<TDbContext>` first, then the interface:

```csharp
public class MemeBackendService(IServiceProvider _serviceProvider)
    : DbServiceBase<MemesDbContext>(_serviceProvider)
    , IMemeBackendService
{
    public virtual async Task<Meme?> GetAsync(MemeId id, CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entity = await dbContext.Memes
            .FindAsync([id.Value], cancellationToken)
            .ConfigureAwait(false);
        return entity?.ToModel();
    }

    public virtual async Task<ImmutableList<Meme>> ListAsync(CancellationToken cancellationToken)
    {
        var dbContext = await DbHub
            .CreateDbContext(cancellationToken)
            .ConfigureAwait(false);
        await using var __ = dbContext.ConfigureAwait(false);

        var entities = await dbContext.Memes
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entities
            .Select(entity => entity.ToModel())
            .ToImmutableList();
    }
}
```

Rules:
- `DbServiceBase<TDbContext>` before interface — always this order
- Primary constructor takes `IServiceProvider _serviceProvider`, passed to base
- DbContext via `DbHub.CreateDbContext(cancellationToken)` — not `IDbContextFactory`
- Always `await using var __ = dbContext.ConfigureAwait(false)` immediately after creation
