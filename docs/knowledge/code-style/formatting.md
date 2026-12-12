# Formatting

Source of truth: `.editorconfig` at repo root.

## Braces — Allman style

When a block is needed, put its opening brace on a new line. For auto-properties and
single-expression accessors, see [Expression Bodies](#expression-bodies).

**Always use braces** for `if`/`else`/`for`/`foreach`/`while`/`using` blocks:

```csharp
if (id == Guid.Empty)
{
    return null;
}

foreach (var tag in tags)
{
    meme.Tags.Add(tag);
}
```

**Exception — LINQ lambda chains:** no braces, expression form only:

```csharp
var slugs = tags
    .Where(tag => tag.IsActive)
    .Select(tag => tag.Slug)
    .ToList();
```

## Method calls

For **three or more arguments**, break after `(` even if the call would fit on
one line. Put each argument on its own line, indented 4 spaces from the call.
Keep `)` on the last argument's line. This applies to standalone calls and to
each call in a LINQ or fluent chain. Count the arguments of each call separately:

```csharp
await _cache
    .SetAsync(
        CacheKeys.Verifier(challenge.ChallengeId),
        ComputeVerifier(code),
        _codeLifetime,
        cancellationToken)
    .ConfigureAwait(false);
```

In a chain, indent the arguments relative to the method, then align the next
method with the previous one:

```csharp
var titles = memes
    .Join(
        owners,
        meme => meme.OwnerId,
        owner => owner.Id,
        (meme, owner) => $"{owner.Name}: {meme.Title}")
    .ToList();
```

Calls with one or two arguments may stay on one line unless another rule
requires wrapping, such as a lambda followed by a cancellation token.

## Method chains

For two or more chained method calls, leave the receiver on the first line.
Move **the first call as well as every subsequent call** to its own line,
starting with `.` and indented 4 spaces. This applies to ordinary methods,
fluent APIs and LINQ, even if the chain fits on one line. A trailing
`.ConfigureAwait(false)` counts as a call.

```csharp
var lookupKey = rawName
    .Trim()
    .ToUpperInvariant();
```

If the chain starts with an **instance method of the current object**, use
`this` as the receiver. Do not add `this` to a standalone call. For a static
method, use its declaring type instead of `this` when a receiver is needed.

```csharp
var session = this
    .GetSession()
    .RequireValid();

var currentSession = GetSession(); // Single call: no this.
```

### LINQ chain formatting

```csharp
// Correct — each call on new line
var entities = await dbContext.Memes
    .Include(meme => meme.Tags)
    .Where(meme =>
        meme.OwnerId == ownerId.Value &&
        meme.IsDraft)
    .ToListAsync(cancellationToken)
    .ConfigureAwait(false);

return entities
    .Select(entity => entity.ToModel())
    .ToImmutableList();

// Wrong — multiple calls on one line
var entities = await dbContext.Memes.Include(meme => meme.Tags).Where(meme => meme.IsDraft).ToListAsync(cancellationToken).ConfigureAwait(false);
```

A single call with a simple predicate can stay on one line:

```csharp
var count = memes.Count(meme => meme.IsDraft);
```

### Predicates and other arguments

- For a predicate with several checks, break after `=>`. Indent the body one level
  (4 spaces) past the lambda parameter and put each top-level check on its own line.
- Keep a parenthesized `&&` or `||` group together if the whole line, including
  indentation, fits within 120 characters. If it does not fit, wrap inside the group.
- When a method takes a lambda **and** other arguments, break after `(` and put
  **every** argument on its own line, including the lambda. A single check stays
  beside `=>`; several checks use the same indentation rule as above. Align the
  next argument with the lambda parameter, not with its body.

```csharp
var previousChallenges = await dbContext.ConfirmationChallenges
    .Where(previous =>
        previous.Purpose == purpose &&
        (previous.UserId == user.Id || previous.SessionDigest == sessionDigest))
    .ToListAsync(cancellationToken)
    .ConfigureAwait(false);

var owner = await dbContext.Users
    .SingleOrDefaultAsync(
        account => account.Id == ownerId,
        cancellationToken)
    .ConfigureAwait(false);

var candidate = await dbContext.Users
    .SingleOrDefaultAsync(
        account =>
            account.Id == userId &&
            account.IsEmailVerified,
        cancellationToken)
    .ConfigureAwait(false);
```

### Operators in wrapped expressions

When breaking an expression at a binary operator, leave the operator at the **end
of the preceding line**. This applies to `&&`, `||`, `==`, `!=`, `??`, arithmetic
operators, and other binary operators. The exception is a wrapped ternary:
put `?` and `:` at the **start** of their respective branches.

```csharp
if (challenge.AttemptsLeft == 0 ||
    challenge.ExpiresAt <= now)
{
    throw InvalidConfirmation();
}

var purpose = user.IsEmailVerified
    ? MemeUserConfirmationPurpose.SignIn
    : MemeUserConfirmationPurpose.SignUp;
```

## Nullable parameters and conditions

Trust non-nullable parameter types inside the application. For `Login login`,
use `login.Validate()`, not `login?.Validate() != true` or `ThrowIfNull(login)`.
This does not replace content validation: a non-null `Login` can still be invalid.
If absence is part of the contract, declare `Login?` and handle it. Validate
untrusted input at the binding or deserialization boundary before passing it on.
Nullable results (such as `SingleOrDefaultAsync` or a cache miss) still need checking.

Keep the decision in an `if` short. Evaluate long expressions, especially
awaited queries, into a named local first:

```csharp
var loginOrEmailTaken = await dbContext.Users
    .AnyAsync(
        account =>
            account.NormalizedLogin == normalizedLogin ||
            account.NormalizedEmail == normalizedEmail,
        cancellationToken)
    .ConfigureAwait(false);
if (loginOrEmailTaken)
{
    return new(SignUpStartingStatus.LoginOrEmailUnavailable);
}
```

Preserve short-circuiting: if a query or mutation should run only for a certain
purpose, check the purpose first and evaluate the expression **inside** that branch.

## Primary Constructors

Prefer primary constructors when the constructor has no logic — only field assignment:

```csharp
// Preferred
public class MemeService(IDbContextFactory<AppDbContext> _dbFactory) : IMemeService
{
    // ...
}

// Only when constructor logic is needed
public class ConfirmationWindow
{
    public TimeSpan Lifetime { get; }

    public ConfirmationWindow(TimeSpan lifetime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        Lifetime = lifetime;
    }
}
```

### Record types — closing parenthesis

Closing `)` stays on the **last parameter's line**, not on a new line:

```csharp
// Correct
public record Meme(
    MemeId Id,
    string? Title,
    DateTime CreatedAt);

// Wrong
public record Meme(
    MemeId Id,
    string? Title,
    DateTime CreatedAt
);
```

## Method signatures

If a single-line method declaration would exceed **120 characters**, including
indentation, wrap after `(`. Put **one parameter per line**, indented 4 spaces
from the declaration. Keep `)` on the last parameter's line. This applies to
both block-bodied and expression-bodied methods, regardless of what makes the
signature long.

```csharp
private async Task<ImmutableList<Chunk>> GetChunksAsync(
    string searchId,
    CancellationToken cancellationToken = default)
{
    // ...
}
```

For an expression-bodied method, keep `=>` on the **same line as `)`**.
If the body needs a new line, break **after** `=>`, not before it:

```csharp
private static Expression<Func<DbMemeUserConfirmationChallenge, bool>> ActiveAttempt(
    DbMemeUserConfirmationChallenge attempt) =>
    ActiveChallenges(
        attempt.SessionDigest,
        attempt.Purpose,
        attempt);
```

## Expression Bodies

| Member kind | Style |
|-------------|-------|
| Methods | Expression-bodied preferred |
| Properties | Expression-bodied preferred |
| Constructors | Block body required |
| Accessors (`get`/`set`) | Use `get; set;` for automatic storage, `=>` for a single expression, and a block for multiple statements |

```csharp
// Method — expression body
public string GetSlug() =>
    Name
        .ToLowerInvariant()
        .Replace(' ', '-');

// Property — expression body
public string DisplayName => $"{Name} ({MediaType})";

public string? AvatarUrl { get; set; }

public DateTime CreatedAt
{
    get => _createdAt.DefaultKind(DateTimeKind.Utc);
    set => _createdAt = value.DefaultKind(DateTimeKind.Utc);
}
```

## var vs Explicit Type

Prefer `var` for locals, including `string`, `int`, and `bool`. Use an explicit type
when there is a concrete reason: for example, the initializer is `null`, a variable
is declared before assignment, or the declared type needs to differ from the inferred one.

```csharp
var sessionDigest = GetSessionDigest(session);
var count = memes.Count;
var isVerified = user.IsEmailVerified;

DateTime? expiresAt = null; // No type to infer from null.
```

## Indentation & Line Endings

- 4 spaces (no tabs) for `.cs` files
- CRLF line endings
- 2 spaces for `.json`, `.xml`, `.csproj`, `.props`

## Modifiers Order

```
public private internal protected async static readonly sealed override abstract
```

## Immutable Collections

Prefer immutable collections for return types and domain model properties:

| Instead of | Use |
|-----------|-----|
| `List<T>` | `ImmutableList<T>` |
| `Dictionary<K,V>` | `ImmutableDictionary<K,V>` |
| `HashSet<T>` | `ImmutableHashSet<T>` |

```csharp
// Service return types
Task<ImmutableList<Meme>> ListByTagAsync(string tag, CancellationToken cancellationToken);

// Domain model properties
public ImmutableList<Tag> Tags { get; init; } = [];
```

Use mutable collections only inside method bodies when building up a result, then convert:

```csharp
var results = new List<Meme>();
// ... build ...
return results.ToImmutableList();
```

## Enums

Always specify underlying type via inheritance. Always assign explicit values:

```csharp
public enum MediaType : byte
{
    Photo = 1,
    Video = 2,
    Gif = 3,
}
```

Rules:
- Underlying type declared (`: byte`, `: int`, `: short`, etc.) — never rely on implicit `int`
- Every member gets explicit value — no implicit 0/1/2/…

## Other

- Omit `this` except as the receiver of a [method chain](#method-chains) starting with an instance method of the current object.
- File-scoped namespaces (see file-namespace.md)
- `using` directives outside namespace
