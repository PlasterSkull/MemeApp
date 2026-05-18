# Session / Auth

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
