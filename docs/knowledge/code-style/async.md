# Async Patterns

## Method Signatures

`CancellationToken cancellationToken` always last.

**Fusion services** — no `= default`. Callers must pass explicitly:
```csharp
Task<MemeDto?> GetAsync(MemeId id, CancellationToken cancellationToken);
Task<ImmutableList<MemeDto>> ListByTagAsync(string tag, CancellationToken cancellationToken);
```

**Non-Fusion methods** — `= default` allowed:
```csharp
Task AddTagAsync(MemeId memeId, string tagSlug, CancellationToken cancellationToken = default);
```

## Task vs ValueTask

- Use `Task<T>` for Fusion compute methods (required by Fusion)
- Use `ValueTask<T>` for hot paths that frequently return synchronously (e.g., cache hits)
- Default to `Task<T>` unless profiling shows ValueTask is worth it

## Never Block

Use `await` to wait for a task. Do not use `.Result`, `.Wait()`, or
`.GetAwaiter().GetResult()` to wait synchronously. For the one permitted use
of `.Result` on already completed parallel tasks, see [Parallel Work](#parallel-work).

```csharp
// Wrong
var meme = _service.GetAsync(id, cancellationToken).Result;

// Correct
var meme = await _service
    .GetAsync(id, cancellationToken)
    .ConfigureAwait(false);
```

## ConfigureAwait

Use `ConfigureAwait(false)` on every `await` — **except** Blazor UI components and their methods (Blazor requires the synchronization context for UI updates).

## Parallel Work

Start independent operations before awaiting `Task.WhenAll`. After that `await`
**completes successfully**, `.Result` is allowed on the same tasks passed to
`WhenAll`: it reads their results without waiting. This exception does not apply
before the `await` or to unrelated tasks.

```csharp
var memeTask = memeService.GetAsync(id, cancellationToken);
var tagsTask = tagService.ListForMemeAsync(id, cancellationToken);
await Task
    .WhenAll(memeTask, tagsTask)
    .ConfigureAwait(false);
var meme = memeTask.Result;
var tags = tagsTask.Result;
```
