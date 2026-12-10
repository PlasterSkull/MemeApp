# Domain Spec: Memes

## Purpose

Домен хранит личную библиотеку мемов пользователя. `Meme` — медиаобъект с ключом в объектном хранилище и метаданными. `Tag` — свободная метка для категоризации; каждый мем несёт произвольное число тегов.

## Aggregates

- `Meme` — медиаобъект (файл + метаданные + теги)
- `Tag` — метка, уникальная по имени в рамках пользователя

## Meme

### Fields

| Field | Type | Notes |
|-------|------|-------|
| Id | `MemeId` | Strongly typed, wraps `Guid` |
| OwnerId | `MemeUserId` | Владелец |
| Title | `string` | |
| Description | `string?` | |
| ContentType | `string` | MIME-тип: `image/jpeg`, `video/mp4`, `image/gif`, etc. |
| Tags | `ImmutableList<TagId>` | |
| IsDraft | `bool` | Черновик — исключается из стандартных выборок |
| CreatedAt | `DateTimeOffset` | |

### Computed Properties

| Property | Type | Formula |
|----------|------|---------|
| StorageKey | `StorageKey` | `new StorageKey($"memes/{Id.Value}")` |

### Queries

- `GetAsync(Session, MemeId)` → `Meme?`
- `ListAsync(Session, MemeFilter)` → `ImmutableList<Meme>` — исключает черновики
- `ListDraftsAsync(MemeUserId)` → `ImmutableList<Meme>` — только черновики

`MemeFilter`:

| Field | Type |
|-------|------|
| TagIds | `IReadOnlyList<TagId>?` |

### Commands

- `AddAsync(AddMemeCommand)` → `Meme`
- `UpdateAsync(UpdateMemeCommand)` → `Meme` — меняет `Title`, `Description`, `Tags`
- `DeleteAsync(DeleteMemeCommand)` → (none)
- `AddTagsAsync(AddMemeTagsCommand)` → (none)
- `RemoveTagsAsync(RemoveMemeTagsCommand)` → (none)

## Tag

### Fields

| Field | Type | Notes |
|-------|------|-------|
| Id | `TagId` | Strongly typed, wraps `Guid` |
| OwnerId | `MemeUserId` | |
| Name | `string` | Уникальное в рамках пользователя |

### Queries

- `GetAsync(Session, TagId)` → `Tag?`
- `ListAsync(Session)` → `ImmutableList<Tag>`

### Commands

- `AddAsync(AddTagCommand)` → `Tag`
- `RenameAsync(RenameTagCommand)` → `Tag`
- `DeleteAsync(DeleteTagCommand)` → (none)
