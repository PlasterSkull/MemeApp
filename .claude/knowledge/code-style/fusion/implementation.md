# Fusion Service Implementation

Class inherits interface only. One base per line:

```csharp
public class SomeBackendService(IDependency _dependency)
    : ISomeBackendService
{
    public virtual async Task<Something?> GetAsync(SomethingId id, CancellationToken cancellationToken)
    {
        return await _dependency.FindAsync(id.Value, cancellationToken).ConfigureAwait(false);
    }

    public virtual async Task<ImmutableList<Something>> ListAsync(CancellationToken cancellationToken)
    {
        var items = await _dependency.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return items.Select(item => item.ToModel()).ToImmutableList();
    }
}
```

Rules:
- All methods `virtual` — both `[ComputeMethod]` and `[CommandHandler]`
- `ConfigureAwait(false)` on every await
- Primary constructor params use `_camelCase`

> **Domain services with EF Core** use `DbServiceBase<TDbContext>` — see `memeapp-domain-impl` skill for that pattern.
