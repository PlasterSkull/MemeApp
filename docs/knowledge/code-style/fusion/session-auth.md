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

## Implementation: resolve user in service

```csharp
// IAuth injected via constructor
var user = await _auth
    .GetUser(session, cancellationToken)
    .ConfigureAwait(false);
User.MustBeAuthenticated.Check(user, nameof(user)); // throws if not authenticated
var ownerId = long.Parse(user.Id); // User.Id is string — parse to match MemeUserId (long)
```

Rules:
- `Session` before all other params, before `CancellationToken`
- Never store `Session` in a field — always pass through call chain
- `User.MustBeAuthenticated` is `Requirement<User>` — call `.Check(user, nameof(user))` to validate
- `User.IsAuthenticated()` is an instance method, `User.MustBeAuthenticated` is a static property
