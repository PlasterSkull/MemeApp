using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Staged separately from normal synchronization; this only sends already persisted intents.
internal sealed class ReplicaDeleteSynchronizerV2(IReplicaDeleteTransportV2 transport, ReplicaStore replica)
{
    internal async Task Push(string token, CancellationToken cancellationToken = default)
    {
        using var lease = await replica.AcquireV2Transition(cancellationToken);
        foreach (var request in replica.PendingDeletesV2())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await transport.Delete(token, replica.AccountId, request, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (result is null || result.OperationId != request.OperationId || result.ItemId != request.ItemId
                || result.BaseRevision != request.BaseRevision || result.Tags is null
                || result.Tags.Length > 100 || result.Tags.Any(x => x is null || x.Length > 100))
                throw new InvalidDataException("Invalid deletion response.");
            replica.CompleteDeleteV2(result);
        }
    }
}
