using System.Text.Json;
using System.Collections.Concurrent;

namespace MemeApp.Sync;

/// <summary>
/// A non-destructive, local import intent journal. Create an intent before opening an
/// ephemeral source. This type does not import, resume, or remove anything by itself.
/// A journal directory must have a single owning application and be access-controlled.
/// </summary>
public sealed class ImportJournal(string root, long maxStagingBytes = 1_000_000_000)
{
    private readonly string _root = Path.GetFullPath(root);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> StageLocks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public async Task<Guid> Begin(ImportIntent intent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(intent);
        Directory.CreateDirectory(_root);
        var id = Guid.NewGuid();
        var directory = DirectoryFor(id);
        Directory.CreateDirectory(directory);
        // CreateNew avoids overwriting anything even in the event of an ID collision.
        await using var file = new FileStream(Path.Combine(directory, "intent.json"), FileMode.CreateNew,
            FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(file, intent, cancellationToken: cancellationToken);
        await file.FlushAsync(cancellationToken);
        file.Flush(flushToDisk: true);
        return id;
    }

    /// <summary>
    /// Copies source into the journal. A failed or interrupted copy remains as an
    /// incomplete artifact and is never automatically overwritten or deleted.
    /// Only call after Begin has returned successfully.
    /// </summary>
    public async Task Stage(Guid id, Stream source, long maxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxStagingBytes);
        var gate = StageLocks.GetOrAdd(_root, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
        var directory = DirectoryFor(id);
        if (!File.Exists(Path.Combine(directory, "intent.json")))
            throw new InvalidOperationException("Import intent is missing.");

        long used = 0;
        foreach (var existing in Directory.EnumerateDirectories(_root))
        {
            var path = Path.Combine(existing, "content.stage");
            if (File.Exists(path))
            {
                var length = new FileInfo(path).Length;
                used = length > maxStagingBytes - used ? maxStagingBytes : used + length;
            }
        }
        var available = maxStagingBytes - used;
        var stagePath = Path.Combine(directory, "content.stage");
        await using (var file = new FileStream(stagePath, FileMode.CreateNew, FileAccess.Write,
            FileShare.Read, 81920, FileOptions.Asynchronous))
        {
            var buffer = new byte[81920];
            long written = 0;
            while (true)
            {
                var remaining = Math.Min(maxBytes, available) - written;
                var readSize = remaining < buffer.Length ? (int)remaining + 1 : buffer.Length;
                var count = await source.ReadAsync(buffer.AsMemory(0, readSize), cancellationToken);
                if (count == 0)
                    break;
                if (count > remaining)
                {
                    if (remaining > 0)
                        await file.WriteAsync(buffer.AsMemory(0, (int)remaining), cancellationToken);
                    if (available < maxBytes)
                        throw new ImportJournalQuotaExceededException();
                    throw new IOException($"Import exceeds the {maxBytes}-byte staging limit.");
                }
                await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                written += count;
            }
            await file.FlushAsync(cancellationToken);
            file.Flush(flushToDisk: true);
        }

        // A marker is published only after the staging stream has closed successfully.
        await using var marker = new FileStream(Path.Combine(directory, "staged"), FileMode.CreateNew,
            FileAccess.Write, FileShare.Read);
        marker.Flush(flushToDisk: true);
        }
        finally
        {
            gate.Release();
        }
    }

    internal async Task SetBitmapMetadata(Guid id, string name, string contentType, CancellationToken cancellationToken)
    {
        var directory = DirectoryFor(id);
        var intent = JsonSerializer.Deserialize<ImportIntent>(await File.ReadAllTextAsync(Path.Combine(directory, "intent.json"), cancellationToken));
        if (intent?.SourceKind != "clipboard" || intent.DisplayName is not null ||
            intent.Metadata is null || !intent.Metadata.TryGetValue("version", out var version) || version != "2" ||
            File.Exists(Path.Combine(directory, "content.stage")))
            throw new InvalidOperationException("Not an unstaged bitmap intent.");
        await using var file = new FileStream(Path.Combine(directory, "bitmap.json"), FileMode.CreateNew,
            FileAccess.Write, FileShare.Read, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(file, new BitmapMetadata(name, contentType), cancellationToken: cancellationToken);
        await file.FlushAsync(cancellationToken);
        file.Flush(flushToDisk: true);
    }

    internal async Task<BitmapMetadata> ReadBitmapMetadata(Guid id, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(Path.Combine(DirectoryFor(id), "bitmap.json"));
        return await JsonSerializer.DeserializeAsync<BitmapMetadata>(file, cancellationToken: cancellationToken)
            ?? throw new InvalidDataException("Invalid bitmap metadata.");
    }

    /// <summary>Returns every directory, including corrupt and orphaned artifacts, without modifying it.</summary>
    public IReadOnlyList<ImportJournalEntry> Inspect()
    {
        if (!Directory.Exists(_root))
            return [];

        var entries = new List<ImportJournalEntry>();
        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            ImportIntent? intent = null;
            string? error = null;
            try
            {
                intent = JsonSerializer.Deserialize<ImportIntent>(File.ReadAllText(Path.Combine(directory, "intent.json")));
                if (intent is null)
                    error = "Intent is empty.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                error = e.Message;
            }

            var stagePath = Path.Combine(directory, "content.stage");
            var hasContent = File.Exists(stagePath);
            entries.Add(new ImportJournalEntry(directory, intent, error, hasContent,
                hasContent && File.Exists(Path.Combine(directory, "staged"))));
        }
        return entries;
    }

    private string DirectoryFor(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("An import ID is required.", nameof(id));
        return Path.Combine(_root, id.ToString("N"));
    }
}

/// <param name="Metadata">Application-owned metadata needed to reconstruct the import.</param>
public sealed record ImportIntent(string SourceKind, string? DisplayName, Dictionary<string, string> Metadata);

/// <param name="IsStaged">The complete-copy marker exists; consumers must still validate content.</param>
public sealed record ImportJournalEntry(string Directory, ImportIntent? Intent, string? Error, bool HasContent, bool IsStaged);

/// <summary>The account journal's retained staged bytes have reached its aggregate limit.</summary>
public sealed class ImportJournalQuotaExceededException() : IOException("Import journal staging quota exceeded; partial data was retained.");

internal sealed record BitmapMetadata(string Name, string ContentType);
