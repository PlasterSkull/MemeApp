using MemeApp.Local.Contracts;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Prototype; calls are safe to retry because identifiers and initial tags are persisted.
public sealed class ReplicaPublish(ILocalLibraryApi api, ReplicaStore replica, string mediaDirectory, long maxMediaBytes)
{
    public async Task PushNew(string token, CancellationToken cancellationToken = default)
    {
        using var lease = await replica.AcquireLegacySync(cancellationToken);
        await PushNewCore(token, cancellationToken);
    }

    internal async Task PushNewCore(string token, CancellationToken cancellationToken)
    {
        var store = new MediaStore(mediaDirectory);
        var transfer = new MediaTransfer(api, mediaDirectory, maxMediaBytes);
        foreach (var item in replica.NewItems())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await store.Verify(item.Media.MediaId, cancellationToken);
            await using var source = store.OpenRead(item.Media.MediaId);
            var uploaded = await transfer.Upload(token, item.UploadId, source, cancellationToken);
            if (!StringComparer.Ordinal.Equals(uploaded, item.Media.MediaId))
                throw new InvalidDataException("Uploaded media changed.");
            await api.CreateWithMedia(token, item.CreateOperationId, item.ItemId, item.InitialTags, uploaded,
                item.Media.ContentType, item.Media.Name, cancellationToken);
            replica.MarkPublished(item.ItemId, item.CreateOperationId);
        }
    }
}
