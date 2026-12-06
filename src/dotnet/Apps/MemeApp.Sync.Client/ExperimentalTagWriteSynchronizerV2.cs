using System.Text.Json;
using MemeApp.Sync;

namespace MemeApp.Sync.Client;

// Experimental only. There is deliberately no ReplicaStore adapter: its V1
// acknowledgement paths cannot reconcile V2 tombstones and observed revisions.
// In particular, removing RequireLegacy from those paths is not safe.
internal interface ITagWriteStoreV2
{
    string AccountId { get; }

    // Must serialize all tag writers and V2 transitions for this database, across
    // processes, until disposed. A failed acquisition must not mutate the store.
    Task<IDisposable> AcquireWriteLease(CancellationToken cancellationToken);

    // Includes retryable pending operations even when the item is now tombstoned.
    // Must not include new work blocked by a tombstone or unresolved conflict.
    IReadOnlyList<Guid> Candidates();

    // Atomically return the existing immutable pending operation, or persist a
    // new operation before returning it. Never replace an uncertain operation.
    // Returns null when no write is appropriate.
    OfflineOperation? Prepare(Guid itemId);

    // Atomically record the result and reconcile it with current local edits,
    // conflicts, tombstones and newer observations. Must be idempotent on a
    // duplicate response and never roll back a newer observation. Retain all
    // local edits and conflict evidence. On inability to reconcile, retain the
    // pending operation and fail without a partial mutation.
    void RecordResult(OfflineOperation operation, TagWriteResultV2 result);
}

// The transport is already authenticated and bound to this owner. AccountId is
// an identity from authentication, not an untrusted request parameter.
internal interface ITagWriteTransportV2
{
    string AccountId { get; }
    Task<TagWriteResultV2> UpdateTags(OfflineOperation operation, CancellationToken cancellationToken);
}

internal sealed record TagWriteResultV2(
    Guid OperationId, Guid ItemId, long BaseRevision,
    string Status, long Revision, string[] Base, string[] Local, string[] Remote, string[] Value);

internal sealed class ExperimentalTagWriteSynchronizerV2(ITagWriteStoreV2 store, ITagWriteTransportV2 transport)
{
    public async Task Synchronize(CancellationToken cancellationToken = default)
    {
        CheckOwner();
        using var lease = await store.AcquireWriteLease(cancellationToken);
        CheckOwner();
        foreach (var itemId in store.Candidates().Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var operation = store.Prepare(itemId);
            if (operation is null) continue;
            if (operation.ItemId != itemId || operation.Id == Guid.Empty || operation.BaseRevision < 1)
                throw new InvalidDataException("Invalid staged tag operation.");
            // Validate the persisted payload before transmitting it. Do not
            // regenerate either the id or payload after an unknown outcome.
            if (JsonSerializer.Deserialize<string[]>(operation.LocalValue) is not { } tags ||
                tags.Any(x => x is null) ||
                JsonSerializer.Deserialize<string[]>(operation.BaseValue) is not { } baseline ||
                baseline.Any(x => x is null))
                throw new InvalidDataException("Invalid staged tag payload.");
            CheckOwner();
            var result = await transport.UpdateTags(operation, cancellationToken);
            CheckOwner();
            if (result is null || result.OperationId != operation.Id || result.ItemId != operation.ItemId ||
                result.BaseRevision != operation.BaseRevision || result.Status is not ("applied" or "conflict" or "deleted") ||
                result.Revision < operation.BaseRevision || result.Base is null ||
                result.Local is null || result.Remote is null || result.Value is null ||
                result.Base.Any(x => x is null) || result.Local.Any(x => x is null) ||
                result.Remote.Any(x => x is null) || result.Value.Any(x => x is null) ||
                (result.Status == "deleted" && (result.Revision <= operation.BaseRevision ||
                    result.Remote.Length != 0 || result.Value.Length != 0)) ||
                !result.Base.SequenceEqual(baseline, StringComparer.Ordinal) ||
                !result.Local.SequenceEqual(tags, StringComparer.Ordinal))
                throw new InvalidDataException("Invalid tag update result; operation remains pending.");
            store.RecordResult(operation, result);
        }
    }

    private void CheckOwner()
    {
        if (string.IsNullOrWhiteSpace(store.AccountId) ||
            !StringComparer.Ordinal.Equals(store.AccountId, transport.AccountId))
            throw new InvalidOperationException("Transport is bound to another account.");
    }
}
