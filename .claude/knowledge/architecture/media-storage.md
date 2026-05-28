# Media Storage

Object storage for meme files (Photo, Video, Gif). Self-hosted MinIO on VPS, accessed via S3-compatible presigned URLs.

## Projects

| Project | Role |
|---------|------|
| `MemeApp.Infrastructure.MediaStorage.Contracts` | Public surface: `IMediaStorage`, `StorageKey` |
| `MemeApp.Infrastructure.MediaStorage` | MinIO implementation: `MinioMediaStorage`, `MediaStorageModule` |

Contracts are internal to the infrastructure layer — consumer domains reference `IMediaStorage` only.

## Key Types

### `StorageKey`

Domain-agnostic strongly-typed wrapper over a string path. Callers construct it themselves:

```csharp
new StorageKey($"memes/{meme.Id.Value}.jpg")
```

### `IMediaStorage`

```csharp
public interface IMediaStorage
{
    Uri GetDownloadUrl(StorageKey key, TimeSpan expiry);
    Task<Uri> GetUploadUrlAsync(StorageKey key, string contentType, CancellationToken cancellationToken);
}
```

`GetDownloadUrl` is synchronous — presigned URL generation is local HMAC, no network call.

## Access Pattern: Presigned URLs

Clients never hold MinIO credentials. The API issues short-lived signed URLs.

**Upload:**
```
Client → POST /upload-url       → API returns presigned PUT URL
Client → PUT <url> + bytes      → MinIO directly (API not involved in transfer)
Client → POST /memes { id, ... } → API persists entity to DB
```

**Download (e.g., listing memes):**
```
Client → GET /memes?page=1
         → query DB (50 items)
         → map each to DTO, generating presigned GET URL per item (local, ~0ms)
         → return MemeDto[] with FileUrl included
Client → GET <FileUrl>          → MinIO verifies HMAC, serves file
```

GET URLs expire after 4 hours. PUT URLs expire after 15 minutes.

## Configuration

`appsettings.json` section (never commit secrets):

```json
{
  "MediaStorage": {
    "Endpoint": "https://minio.yourvps.com",
    "AccessKey": "...",
    "SecretKey": "...",
    "Bucket": "memes"
  }
}
```

`MinioSettings` uses `required` properties — startup fails immediately if any field is missing.

## DI Registration

`MediaStorageModule` registers `IAmazonS3` (via factory lambda for proper disposal) and `IMediaStorage → MinioMediaStorage`. Wire it into the app's module graph via `[DependsOn<MediaStorageModule>]`.

`ForcePathStyle = true` is required for MinIO — it uses `endpoint/bucket/key` paths, not virtual-hosted style.
