using System.Text.Json;
using MemeApp.Local.Contracts;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Prototype full snapshot download. Callers must treat an exception as an incomplete snapshot.
public sealed class ReplicaDownload(ILocalLibraryApi api, ReplicaStore replica, string mediaDirectory, long maxMediaBytes)
{
    private sealed record RemoteMedia(string MediaId, string ContentType, string Name);
    private sealed record RemoteEntry(Guid ItemId, long Revision, string[] Tags, RemoteMedia? Media);
    private sealed record RemotePage(long Version, bool HasMore, string Next, RemoteEntry[] Entries);

    public async Task Pull(string token, CancellationToken cancellationToken = default)
    {
        using var lease = await replica.AcquireLegacySync(cancellationToken);
        await PullCore(token, cancellationToken);
    }

    internal async Task PullCore(string token, CancellationToken cancellationToken)
    {
        var media = new MediaStore(mediaDirectory);
        var transfer = new MediaTransfer(api, mediaDirectory, maxMediaBytes);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            string after = "";
            long? version = null;
            var changed = false;
            var entries = new List<RemoteEntry>();
            while (true)
            {
                var json = await api.ListPage(token, after, 20, cancellationToken);
                var page = JsonSerializer.Deserialize<RemotePage>(json) ?? throw new InvalidDataException("Invalid library page.");
                if (page.Version < 0 || page.Entries is null || page.Entries.Length > 20 || page.Next is null)
                    throw new InvalidDataException("Invalid library page.");
                version ??= page.Version;
                if (page.Version != version)
                {
                    changed = true;
                    break;
                }
                foreach (var entry in page.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry is null || entry.ItemId == Guid.Empty || entry.Revision < 1 || entry.Tags is null || entry.Media is null)
                        throw new InvalidDataException("Invalid library entry.");
                    var cursor = entry.ItemId.ToString("D");
                    if (StringComparer.Ordinal.Compare(cursor, after) <= 0)
                        throw new InvalidDataException("Invalid library cursor.");
                    after = cursor;
                    entries.Add(entry);
                }
                if (page.Next != (page.Entries.Length == 0 ? "" : after))
                    throw new InvalidDataException("Invalid library cursor.");
                if (!page.HasMore)
                    break;
                if (page.Entries.Length == 0)
                    throw new InvalidDataException("Invalid library cursor.");
            }
            if (changed)
                continue;
            foreach (var entry in entries)
            {
                var remoteMedia = entry.Media!;
                try { await media.Verify(remoteMedia.MediaId, cancellationToken); }
                catch (FileNotFoundException) { await transfer.Download(token, remoteMedia.MediaId, cancellationToken); }
                catch (InvalidDataException) { await transfer.Download(token, remoteMedia.MediaId, cancellationToken, recoverCorrupt: true); }
            }
            var finalJson = await api.ListPage(token, "", 1, cancellationToken);
            var finalPage = JsonSerializer.Deserialize<RemotePage>(finalJson) ?? throw new InvalidDataException("Invalid library version.");
            if (finalPage.Version < 0 || finalPage.Entries is null || finalPage.Entries.Length > 1 || finalPage.Next is null
                || (finalPage.Entries.Length == 0 && (finalPage.HasMore || finalPage.Next != ""))
                || (finalPage.Entries.Length == 1 && (finalPage.Entries[0] is null
                    || finalPage.Entries[0].ItemId == Guid.Empty || finalPage.Next != finalPage.Entries[0].ItemId.ToString("D"))))
                throw new InvalidDataException("Invalid library version page.");
            if (finalPage.Version == version)
            {
                cancellationToken.ThrowIfCancellationRequested();
                replica.InstallSnapshot(entries.Select(entry => (entry.ItemId, entry.Revision, entry.Tags,
                    new ReplicaMedia(entry.ItemId, entry.Media!.MediaId, entry.Media.ContentType, entry.Media.Name))).ToArray());
                return;
            }
        }
        throw new InvalidOperationException("Library changed repeatedly while downloading; retry.");
    }
}
