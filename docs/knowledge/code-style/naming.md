# Naming Conventions

## Types

| Kind | Convention | Example |
|------|-----------|---------|
| Class | PascalCase | `MemeService`, `TagRepository` |
| Interface | `I` + PascalCase | `IMemeService`, `ITagRepository` |
| Enum | PascalCase | `MediaType` |
| Enum member | PascalCase | `MediaType.Photo` |
| Record / Struct | PascalCase | `TagSlug` |

## Members

| Kind | Convention | Example |
|------|-----------|---------|
| Public method | PascalCase | `GetAsync`, `AddTagAsync` |
| Public property | PascalCase | `CreatedAt`, `MediaType` |
| Private field | `_camelCase` | `_repository`, `_logger` |
| Primary constructor parameter (service) | `_camelCase` | `_dbFactory`, `_auth` |
| Local variable | camelCase | `meme`, `tagSlug` |
| Parameter | camelCase | `memeId`, `cancellationToken` |
| Const | PascalCase | `MaxTagLength` |

## Services and Interfaces

Interface in `Contracts/`, implementation in `Services/`.
Names match exactly minus the `I` prefix:

```
IMemeService  →  MemeService
ITagService   →  TagService
```

## Async Methods

All async methods end in `Async`:

```csharp
Task<Meme?> GetAsync(...)
Task AddTagAsync(...)
Task<ImmutableList<Meme>> ListByTagAsync(...)
```

## Lambda Variables (LINQ)

Name lambda parameters after what they represent, not with single letters or ad hoc abbreviations:

```csharp
// Correct
memes.Where(meme => meme.MediaType == MediaType.Gif)
tags.Select(tag => tag.Slug)
collections.OrderBy(collection => collection.Name)

// Wrong
memes.Where(m => m.MediaType == MediaType.Gif)
tags.Select(t => t.Slug)
```

## Abbreviations

Prefer full words. Established domain and framework terms are fine: `dbContext`
for an EF `DbContext`, `_dbFactory` for its factory, `_auth` for Fusion `IAuth`,
and `userId` for a user identifier. Do not shorten names just to save space:
use `transaction`, `exception`, and `user` rather than `tx`, `e`, and `x`.
