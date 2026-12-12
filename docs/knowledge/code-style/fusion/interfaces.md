# Fusion Service Interfaces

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
- `[CommandHandler]` on mutation methods — on the **interface**, not the implementation
- Return `Task<T>` for a result and `Task` for a command without a result. Do not return `ValueTask` or plain `T`.
- `CancellationToken cancellationToken` always last — **no `= default`**
