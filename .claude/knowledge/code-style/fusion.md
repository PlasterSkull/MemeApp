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

---

## Invalidation

```csharp
public virtual async Task DeleteAsync(DeleteSomethingCommand command, CancellationToken cancellationToken)
{
    await _dependency.DeleteAsync(command.Id.Value, cancellationToken).ConfigureAwait(false);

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
