# Fusion Invalidation

```csharp
public virtual async Task DeleteAsync(DeleteSomethingCommand command, CancellationToken cancellationToken)
{
    await _dependency
        .DeleteAsync(command.Id.Value, cancellationToken)
        .ConfigureAwait(false);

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
