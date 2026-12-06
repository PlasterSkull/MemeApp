using System.Text.Json;

namespace MemeApp.Sync;

/// <summary>
/// Known-metadata imports. Begin must finish before the caller opens the source.
/// Staged bytes and failed copies are retained; recovery is explicitly requested.
/// The journal and replica must belong to the same account and have one owner.
/// </summary>
public sealed class JournaledImport(ImportJournal journal, ReplicaStore replica, MediaStore media, long maxBytes)
{
    public async Task<Guid> Begin(string sourceKind, string name, string contentType, string[] tags, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKind);
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Length > 100 || tags.Any(x => x is null || x.Length > 100))
            throw new ArgumentException("Invalid import tags.", nameof(tags));
        Validate(name, contentType);
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var metadata = new Dictionary<string, string>
        {
            ["version"] = "1",
            ["itemId"] = Guid.NewGuid().ToString("N"),
            ["contentType"] = contentType,
            ["tags"] = JsonSerializer.Serialize(tags),
        };
        return await journal.Begin(new ImportIntent(sourceKind, name, metadata), cancellationToken);
    }

    public Task Stage(Guid id, Stream source, CancellationToken cancellationToken = default) =>
        journal.Stage(id, source, maxBytes, cancellationToken);

    /// <summary>Records bitmap intent before opening a source whose type is not yet known.</summary>
    public async Task<Guid> BeginBitmap(string[] tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Length > 100 || tags.Any(x => x is null || x.Length > 100))
            throw new ArgumentException("Invalid import tags.", nameof(tags));
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        return await journal.Begin(new ImportIntent("clipboard", null, new()
        {
            ["version"] = "2",
            ["itemId"] = Guid.NewGuid().ToString("N"),
            ["tags"] = JsonSerializer.Serialize(tags),
        }), cancellationToken);
    }

    /// <summary>Persists the observed bitmap type exactly once before staging.</summary>
    public Task SetBitmapType(Guid id, string contentType, CancellationToken cancellationToken = default)
    {
        var name = contentType switch
        {
            "image/png" => "clipboard.png",
            "image/jpeg" => "clipboard.jpg",
            "image/gif" => "clipboard.gif",
            _ => throw new ArgumentException("Unsupported clipboard image.", nameof(contentType)),
        };
        return journal.SetBitmapMetadata(id, name, contentType, cancellationToken);
    }

    /// <summary>Replays only a complete entry, without deleting or altering the journal.</summary>
    public async Task<Guid> Recover(Guid id, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("An import ID is required.", nameof(id));
        var entry = journal.Inspect().SingleOrDefault(x =>
            StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(x.Directory), id.ToString("N")))
            ?? throw new InvalidOperationException("Import intent not found.");
        if (!entry.IsStaged || entry.Error is not null || entry.Intent is null)
            throw new InvalidOperationException("Import is not completely staged.");
        var intent = entry.Intent;
        if (string.IsNullOrWhiteSpace(intent.SourceKind))
            throw new InvalidDataException("Invalid import source.");
        var metadata = intent.Metadata;
        if (metadata is null || !metadata.TryGetValue("version", out var version) || version is not ("1" or "2") ||
            !metadata.TryGetValue("itemId", out var itemText) || !Guid.TryParseExact(itemText, "N", out var itemId) || itemId == Guid.Empty ||
            !metadata.TryGetValue("tags", out var tagsText))
            throw new InvalidDataException("Invalid import metadata.");
        string? name = intent.DisplayName;
        string? contentType;
        if (version == "2")
        {
            if (intent.SourceKind != "clipboard" || name is not null)
                throw new InvalidDataException("Invalid bitmap intent.");
            var bitmap = await journal.ReadBitmapMetadata(id, cancellationToken);
            name = bitmap.Name;
            contentType = bitmap.ContentType;
            if ((name, contentType) is not (("clipboard.png", "image/png") or ("clipboard.jpg", "image/jpeg") or ("clipboard.gif", "image/gif")))
                throw new InvalidDataException("Invalid bitmap metadata.");
        }
        else if (!metadata.TryGetValue("contentType", out contentType))
            throw new InvalidDataException("Invalid import metadata.");
        Validate(name, contentType);
        var tags = JsonSerializer.Deserialize<string[]>(tagsText) ?? throw new InvalidDataException("Invalid import tags.");
        if (tags.Any(x => x is null))
            throw new InvalidDataException("Invalid import tags.");
        await using var staged = new FileStream(Path.Combine(entry.Directory, "content.stage"), FileMode.Open,
            FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
        var mediaId = await media.PutRetainingArtifacts(staged, maxBytes, cancellationToken);
        await replica.CreateJournalLocal(id, intent.SourceKind, itemId, tags, mediaId, contentType!, name!, media, cancellationToken);
        return itemId;
    }

    private static void Validate(string? name, string? contentType)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 ||
            contentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm"))
            throw new ArgumentException("Invalid import metadata.");
    }
}
