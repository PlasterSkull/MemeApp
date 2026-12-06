using System.Text.Json;
using System.Text.Json.Serialization;
using MemeApp.Local.Contracts;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Staged only: not wired into the V1 synchronizer. No writes or deletion RPCs.
internal sealed class ReplicaDownloadV2(ILocalLibraryApi api, ReplicaStore replica, string mediaDirectory, long maxMediaBytes)
{
    private const int MaxEntries = 10000;
    private sealed record RemoteMedia([property: JsonRequired] string MediaId, [property: JsonRequired] string ContentType, [property: JsonRequired] string Name);
    private sealed record Entry([property: JsonRequired] Guid ItemId, [property: JsonRequired] long Revision,
        [property: JsonRequired] bool Deleted, [property: JsonRequired] string[]? Tags, [property: JsonRequired] RemoteMedia? Media);
    private sealed record Page([property: JsonRequired] long Version, [property: JsonRequired] bool HasMore,
        [property: JsonRequired] string Next, [property: JsonRequired] Entry[] Entries);

    internal async Task Pull(string token, CancellationToken cancellationToken = default)
    {
        if (maxMediaBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxMediaBytes));
        using var transition = await replica.AcquireV2Transition(cancellationToken);
        var media = new MediaStore(mediaDirectory);
        var transfer = new MediaTransfer(api, mediaDirectory, maxMediaBytes);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var entries = new List<Entry>();
            var after = "";
            long? version = null;
            var changed = false;
            while (true)
            {
                var page = await GetPage(token, after, 20, cancellationToken);
                version ??= page.Version;
                if (version != page.Version) { changed = true; break; }
                foreach (var entry in page.Entries)
                {
                    ValidateEntry(entry);
                    var cursor = entry.ItemId.ToString("D");
                    if (StringComparer.Ordinal.Compare(cursor, after) <= 0)
                        throw new InvalidDataException("Invalid V2 cursor.");
                    after = cursor;
                    if (entries.Count >= MaxEntries)
                        throw new InvalidDataException("V2 snapshot exceeds entry limit.");
                    entries.Add(entry);
                }
                if (page.Next != (page.Entries.Length == 0 ? "" : after) || (page.HasMore && page.Entries.Length == 0))
                    throw new InvalidDataException("Invalid V2 cursor.");
                if (!page.HasMore) break;
            }
            if (changed) continue;
            foreach (var entry in entries.Where(x => x.Media is not null))
            {
                var id = entry.Media!.MediaId;
                try
                {
                    using var existing = media.OpenRead(id);
                    if (existing.Length == 0 || existing.Length > maxMediaBytes)
                        throw new InvalidDataException("Cached media exceeds the configured limit or is empty.");
                }
                catch (FileNotFoundException) { }
                try { await media.Verify(id, cancellationToken); }
                catch (FileNotFoundException) { await transfer.Download(token, id, cancellationToken); }
                // Recovery retains the prior corrupt bytes in quarantine.
                catch (InvalidDataException) { await transfer.Download(token, id, cancellationToken, recoverCorrupt: true); }
                using var file = media.OpenRead(id);
                if (file.Length == 0 || file.Length > maxMediaBytes)
                    throw new InvalidDataException("Cached media exceeds the configured limit or is empty.");
            }
            var final = await GetPage(token, "", 1, cancellationToken);
            ValidateFinalPage(final);
            if (final.Version != version) continue;
            cancellationToken.ThrowIfCancellationRequested();
            await transition.InstallSnapshotAsync(entries.Select(x => new ReplicaSnapshotEntryV2(x.ItemId, x.Revision, x.Deleted, x.Tags,
                x.Media is null ? null : new ReplicaMedia(x.ItemId, x.Media.MediaId, x.Media.ContentType, x.Media.Name))).ToArray(), media, maxMediaBytes, cancellationToken);
            return;
        }
        throw new InvalidOperationException("Library changed repeatedly while downloading; retry.");
    }

    private async Task<Page> GetPage(string token, string after, int limit, CancellationToken cancellationToken)
    {
        var json = await api.ListPageV2(token, after, limit, cancellationToken);
        if (json is null || json.Length > 1024 * 1024) throw new InvalidDataException("Invalid V2 page size.");
        var page = JsonSerializer.Deserialize<Page>(json) ?? throw new InvalidDataException("Invalid V2 page.");
        if (page.Version < 0 || page.Entries is null || page.Entries.Length > limit || page.Next is null)
            throw new InvalidDataException("Invalid V2 page.");
        return page;
    }

    private static void ValidateFinalPage(Page page)
    {
        if (page.Entries.Length == 0)
        {
            if (page.HasMore || page.Next != "") throw new InvalidDataException("Invalid V2 version page.");
            return;
        }
        var entry = page.Entries[0];
        ValidateEntry(entry);
        if (page.Next != entry.ItemId.ToString("D"))
            throw new InvalidDataException("Invalid V2 version page.");
    }

    private static void ValidateEntry(Entry entry)
    {
        if (entry is null || entry.ItemId == Guid.Empty || entry.Revision < 1
            || (entry.Deleted && (entry.Tags is not null || entry.Media is not null))
            || (!entry.Deleted && entry.Tags is null)
            || (entry.Tags is not null && (entry.Tags.Length > 100 || entry.Tags.Any(x => x is null || x.Length > 100))))
            throw new InvalidDataException("Invalid V2 entry.");
        if (entry.Media is { } media && (media.MediaId is null || media.MediaId.Length != 64
            || media.MediaId.Any(x => !((x >= '0' && x <= '9') || (x >= 'a' && x <= 'f')))
            || media.ContentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm")
            || string.IsNullOrWhiteSpace(media.Name) || media.Name.Length > 200))
            throw new InvalidDataException("Invalid V2 media.");
    }
}
