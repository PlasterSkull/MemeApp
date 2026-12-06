using System.Text.Json;
using MemeApp.Local.Contracts;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Prototype synchronization pass. The caller schedules retries and handles cancellation/errors.
public sealed class ReplicaSynchronizer(ILocalLibraryApi api, ReplicaStore replica, string mediaDirectory, long maxMediaBytes)
{
    private sealed record UpdateResult(string Status, long Revision, string[] Base, string[] Local, string[] Remote, string[] Value);

    public async Task<bool> Synchronize(string token, CancellationToken cancellationToken = default)
    {
        await new ReplicaPublish(api, replica, mediaDirectory, maxMediaBytes).PushNew(token, cancellationToken);
        foreach (var item in replica.List())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.HasConflict || item.ServerRevision == 0)
                continue;
            var operation = replica.Prepare(item.Id);
            if (operation is null)
                continue;
            var tags = JsonSerializer.Deserialize<string[]>(operation.LocalValue) ?? throw new InvalidDataException("Invalid local operation.");
            var json = await api.UpdateTags(token, operation.Id, item.Id, operation.BaseRevision, tags, cancellationToken);
            var result = JsonSerializer.Deserialize<UpdateResult>(json) ?? throw new InvalidDataException("Invalid server response.");
            if (result.Status == "applied")
                replica.Applied(item.Id, operation.Id, result.Revision, result.Value);
            else if (result.Status == "conflict")
                replica.Conflict(item.Id, operation.Id, result.Revision, result.Remote);
            else
                throw new InvalidDataException("Invalid server update status.");
        }
        if (replica.List().Any(x => x.HasConflict))
            return false;
        await new ReplicaDownload(api, replica, mediaDirectory, maxMediaBytes).Pull(token, cancellationToken);
        return true;
    }
}
