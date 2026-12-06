using System.Text.Json;
using MemeApp.Local.Contracts;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Prototype full snapshot download. Callers must treat an exception as an incomplete snapshot.
public sealed class ReplicaDownload(ILocalLibraryApi api, ReplicaStore replica, string mediaDirectory, long maxMediaBytes)
{
    private sealed record RemoteMedia(string MediaId, string ContentType, string Name);
    private sealed record RemoteEntry(Guid ItemId, long Revision, string[] Tags, RemoteMedia? Media);

    public async Task Pull(string token, CancellationToken cancellationToken = default)
    {
        var json = await api.List(token, cancellationToken);
        var entries = JsonSerializer.Deserialize<RemoteEntry[]>(json) ?? throw new InvalidDataException("Invalid library snapshot.");
        var media = new MediaStore(mediaDirectory);
        var transfer = new MediaTransfer(api, mediaDirectory, maxMediaBytes);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Media is null)
                throw new InvalidDataException("Server entry has no complete media.");
            try { await media.Verify(entry.Media.MediaId, cancellationToken); }
            catch (FileNotFoundException) { await transfer.Download(token, entry.Media.MediaId, cancellationToken); }
            var local = replica.Read(entry.ItemId);
            if (local is null || local.ServerRevision != entry.Revision)
                replica.Install(entry.ItemId, entry.Revision, entry.Tags);
            else if (!local.ServerTags.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(entry.Tags))
                throw new InvalidDataException("Server revision changed content.");
            await replica.InstallMedia(entry.ItemId, entry.Media.MediaId, entry.Media.ContentType, entry.Media.Name, media, cancellationToken);
        }
    }
}
