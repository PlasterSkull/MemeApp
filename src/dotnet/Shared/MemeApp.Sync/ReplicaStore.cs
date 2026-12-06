using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MemeApp.Sync;

// Prototype transactional metadata replica. Original media and initial authentication are separate.
public sealed class ReplicaStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly string _protocolLockPath;
    public string AccountId { get; }
    internal Guid ReplicaId { get; }

    public ReplicaStore(string path, string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        AccountId = accountId;
        _protocolLockPath = Path.GetFullPath(path) + ".protocol.lock";
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            _db.Open();
            using (var schema = _db.CreateCommand())
            {
                schema.CommandText = """
                    PRAGMA foreign_keys = ON;
                    CREATE TABLE IF NOT EXISTS ReplicaOwner (Id TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaIdentityV2 (Id INTEGER PRIMARY KEY CHECK (Id = 1), ReplicaId TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaState (Id INTEGER PRIMARY KEY CHECK (Id = 1), InitialSnapshotComplete INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaItems (
                        Id TEXT PRIMARY KEY NOT NULL, Revision INTEGER NOT NULL, ServerTags TEXT NOT NULL,
                        DesiredTags TEXT NOT NULL, Conflict INTEGER NOT NULL DEFAULT 0);
                    CREATE TABLE IF NOT EXISTS ReplicaPending (
                        OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL UNIQUE,
                        BaseRevision INTEGER NOT NULL, BaseTags TEXT NOT NULL, SubmittedTags TEXT NOT NULL,
                        FOREIGN KEY (ItemId) REFERENCES ReplicaItems(Id));
                    CREATE TABLE IF NOT EXISTS ReplicaMedia (
                        ItemId TEXT PRIMARY KEY NOT NULL, MediaId TEXT NOT NULL, ContentType TEXT NOT NULL, Name TEXT NOT NULL,
                        FOREIGN KEY (ItemId) REFERENCES ReplicaItems(Id));
                    CREATE TABLE IF NOT EXISTS ReplicaNewItems (
                        ItemId TEXT PRIMARY KEY NOT NULL, UploadId TEXT NOT NULL, CreateOperationId TEXT NOT NULL,
                        AttachOperationId TEXT NOT NULL, InitialTags TEXT NOT NULL,
                        FOREIGN KEY (ItemId) REFERENCES ReplicaItems(Id));
                    CREATE TABLE IF NOT EXISTS ReplicaConflicts (
                        OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL, RemoteRevision INTEGER NOT NULL,
                        BaseTags TEXT NOT NULL, SubmittedTags TEXT NOT NULL, LocalTags TEXT NOT NULL, RemoteTags TEXT NOT NULL,
                        Resolved INTEGER NOT NULL DEFAULT 0);
                    CREATE TABLE IF NOT EXISTS ReplicaOperationIds (Id TEXT PRIMARY KEY NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaImportReceipts (
                        ItemId TEXT PRIMARY KEY NOT NULL, ImportId TEXT NOT NULL UNIQUE, SourceKind TEXT NOT NULL,
                        MediaId TEXT NOT NULL, ContentType TEXT NOT NULL,
                        Name TEXT NOT NULL, InitialTags TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaTombstonesV2 (
                        ItemId TEXT PRIMARY KEY NOT NULL, Revision INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaProtocolV2 (Id INTEGER PRIMARY KEY CHECK (Id = 1));
                    CREATE TABLE IF NOT EXISTS ReplicaTagWritesV2 (
                        OperationId TEXT PRIMARY KEY NOT NULL,
                        FOREIGN KEY (OperationId) REFERENCES ReplicaPending(OperationId));
                    CREATE TABLE IF NOT EXISTS ReplicaTagWriteReceiptsV2 (
                        OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL,
                        BaseRevision INTEGER NOT NULL, Status TEXT NOT NULL, Revision INTEGER NOT NULL,
                        BaseTags TEXT NOT NULL, LocalTags TEXT NOT NULL, RemoteTags TEXT NOT NULL, ValueTags TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaTagWriteApplicationsV2 (
                        OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL, Outcome TEXT NOT NULL,
                        FOREIGN KEY (OperationId) REFERENCES ReplicaTagWriteReceiptsV2(OperationId));
                    CREATE TABLE IF NOT EXISTS ReplicaTagReconciliationCheckpointsV2 (
                        CheckpointId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL, Snapshot TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaTagReconciliationVersionV2 (
                        Id INTEGER PRIMARY KEY CHECK (Id = 1), Version INTEGER NOT NULL);
                    INSERT OR IGNORE INTO ReplicaTagReconciliationVersionV2 (Id, Version) VALUES (1, 1);
                    CREATE TABLE IF NOT EXISTS ReplicaManualTagDecisionsV2 (
                        DecisionId TEXT PRIMARY KEY NOT NULL, CheckpointId TEXT NOT NULL,
                        OperationId TEXT NOT NULL, ItemId TEXT NOT NULL, ChosenTags TEXT NOT NULL,
                        FOREIGN KEY (CheckpointId) REFERENCES ReplicaTagReconciliationCheckpointsV2(CheckpointId));
                    CREATE TABLE IF NOT EXISTS ReplicaManualTagApplicationsV2 (
                        DecisionId TEXT PRIMARY KEY NOT NULL, OperationId TEXT NOT NULL UNIQUE,
                        FOREIGN KEY (DecisionId) REFERENCES ReplicaManualTagDecisionsV2(DecisionId));
                    CREATE TABLE IF NOT EXISTS ReplicaDeletesV2 (
                        OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL UNIQUE,
                        BaseRevision INTEGER NOT NULL, Status TEXT, ResultRevision INTEGER,
                        ResultDeleted INTEGER, ResultTags TEXT,
                        FOREIGN KEY (ItemId) REFERENCES ReplicaItems(Id));
                    CREATE TABLE IF NOT EXISTS ReplicaDeleteHistoryV2 (
                        OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL,
                        BaseRevision INTEGER NOT NULL, Status TEXT NOT NULL, ResultRevision INTEGER NOT NULL,
                        ResultDeleted INTEGER NOT NULL, ResultTags TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaDeleteDecisionIntentsV2 (
                        DecisionId TEXT PRIMARY KEY NOT NULL, OperationId TEXT NOT NULL,
                        ExpectedRevision INTEGER NOT NULL, Choice TEXT NOT NULL,
                        FOREIGN KEY (OperationId) REFERENCES ReplicaDeleteHistoryV2(OperationId));
                    CREATE TABLE IF NOT EXISTS ReplicaObservedRemoteV2 (
                        ItemId TEXT PRIMARY KEY NOT NULL, Revision INTEGER NOT NULL,
                        Deleted INTEGER NOT NULL, Tags TEXT);
                    CREATE TABLE IF NOT EXISTS ReplicaObservedMediaV2 (
                        ItemId TEXT NOT NULL, Revision INTEGER NOT NULL, MediaJson TEXT NOT NULL,
                        PRIMARY KEY (ItemId, Revision));
                    CREATE TABLE IF NOT EXISTS ReplicaDeleteDecisionsV2 (
                        DecisionId TEXT PRIMARY KEY NOT NULL, ConflictOperationId TEXT NOT NULL,
                        ResolutionOperationId TEXT NOT NULL UNIQUE, ItemId TEXT NOT NULL,
                        Payload TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaDeleteDecisionSupersessionsV2 (
                        PreviousDecisionId TEXT PRIMARY KEY NOT NULL, NewDecisionId TEXT NOT NULL UNIQUE,
                        FOREIGN KEY (PreviousDecisionId) REFERENCES ReplicaDeleteDecisionsV2(DecisionId),
                        FOREIGN KEY (NewDecisionId) REFERENCES ReplicaDeleteDecisionsV2(DecisionId));
                    CREATE TABLE IF NOT EXISTS ReplicaDeleteDecisionApplicationsV2 (
                        DecisionId TEXT PRIMARY KEY NOT NULL, Status TEXT NOT NULL, DeleteOperationId TEXT,
                        FOREIGN KEY (DecisionId) REFERENCES ReplicaDeleteDecisionsV2(DecisionId));
                    CREATE TABLE IF NOT EXISTS ReplicaDeleteLocalBaseV2 (
                        ItemId TEXT PRIMARY KEY NOT NULL, BaseTags TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS ReplicaManualKeepAuditV2 (
                        DecisionId TEXT PRIMARY KEY NOT NULL, PreviousRevision INTEGER NOT NULL, PreviousServerTags TEXT NOT NULL,
                        FOREIGN KEY (DecisionId) REFERENCES ReplicaDeleteDecisionsV2(DecisionId));
                    """;
                schema.ExecuteNonQuery();
            }
            using var tx = _db.BeginTransaction();
            // Older experimental databases coupled immutable history to the
            // active pending row. Copy every row atomically into an independent
            // table before retiring that schema; no receipt is discarded.
            using (var foreignKeys = Command(tx, "SELECT 1 FROM pragma_foreign_key_list('ReplicaTagWriteReceiptsV2') LIMIT 1"))
            {
                if (foreignKeys.ExecuteScalar() is not null)
                {
                    Execute(tx, """
                        CREATE TABLE ReplicaTagWriteReceiptsV2_Independent (
                            OperationId TEXT PRIMARY KEY NOT NULL, ItemId TEXT NOT NULL,
                            BaseRevision INTEGER NOT NULL, Status TEXT NOT NULL, Revision INTEGER NOT NULL,
                            BaseTags TEXT NOT NULL, LocalTags TEXT NOT NULL, RemoteTags TEXT NOT NULL, ValueTags TEXT NOT NULL);
                        INSERT INTO ReplicaTagWriteReceiptsV2_Independent
                            SELECT OperationId, ItemId, BaseRevision, Status, Revision, BaseTags, LocalTags, RemoteTags, ValueTags
                            FROM ReplicaTagWriteReceiptsV2;
                        DROP TABLE ReplicaTagWriteReceiptsV2;
                        ALTER TABLE ReplicaTagWriteReceiptsV2_Independent RENAME TO ReplicaTagWriteReceiptsV2;
                        """);
                }
            }
            // Replace the former one-decision-ever constraint with a durable
            // supersession chain. Existing decision rows are never changed.
            Execute(tx, "DROP INDEX IF EXISTS IX_ReplicaDeleteDecisionsV2_Conflict");
            using var query = Command(tx, "SELECT Id FROM ReplicaOwner LIMIT 1");
            var existing = (string?)query.ExecuteScalar();
            if (existing is null)
                Execute(tx, "INSERT INTO ReplicaOwner (Id) VALUES ($owner)", ("$owner", accountId));
            else if (!StringComparer.Ordinal.Equals(accountId, existing))
                throw new InvalidOperationException("Replica belongs to another account.");
            // A stable identity distinguishes separately created databases even
            // when their owner and visible content happen to be identical.
            using (var identity = Command(tx, "SELECT ReplicaId FROM ReplicaIdentityV2 WHERE Id = 1"))
            {
                var stored = (string?)identity.ExecuteScalar();
                if (stored is null)
                {
                    ReplicaId = Guid.NewGuid();
                    Execute(tx, "INSERT INTO ReplicaIdentityV2 (Id, ReplicaId) VALUES (1, $id)", ("$id", Id(ReplicaId)));
                }
                else if (!Guid.TryParseExact(stored, "D", out var parsed) || parsed == Guid.Empty)
                    throw new InvalidDataException("Invalid replica identity.");
                else
                    ReplicaId = parsed;
            }
            // Earlier manual-support builds wrote an explicit null property on
            // ordinary decisions. Old binaries compare JSON bytes, so remove
            // only that null while retaining the decision's semantic payload.
            Execute(tx, """
                UPDATE ReplicaDeleteDecisionsV2 SET Payload = json_remove(Payload, '$.ChosenTags')
                WHERE json_type(Payload, '$.ChosenTags') = 'null'
                  AND json_extract(Payload, '$.Choice') IN ('keep', 'delete-latest')
                """);
            // Older replicas stored completed outcomes only in the active table.
            // Copy rather than move them: no existing blocking or reconciliation state changes.
            Execute(tx, """
                INSERT OR IGNORE INTO ReplicaDeleteHistoryV2
                    (OperationId, ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags)
                SELECT OperationId, ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags
                FROM ReplicaDeletesV2 WHERE Status IS NOT NULL
                """);
            using (var mismatch = Command(tx, """
                SELECT 1 FROM ReplicaDeletesV2 d JOIN ReplicaDeleteHistoryV2 h ON h.OperationId = d.OperationId
                WHERE d.Status IS NOT NULL AND (d.ItemId IS NOT h.ItemId OR d.BaseRevision IS NOT h.BaseRevision
                    OR d.Status IS NOT h.Status OR d.ResultRevision IS NOT h.ResultRevision
                    OR d.ResultDeleted IS NOT h.ResultDeleted OR d.ResultTags IS NOT h.ResultTags) LIMIT 1
                """))
                if (mismatch.ExecuteScalar() is not null) throw new InvalidDataException("Delete history disagrees with active outcome.");
            // Seed upgraded replicas from all durable observations. This cannot
            // recover live snapshots that an older version previously discarded.
            var seeds = new List<(Guid Id, long Revision, bool Deleted, string? Tags)>();
            using (var seed = Command(tx, """
                SELECT i.Id, i.Revision, i.ServerTags, d.ResultRevision, d.ResultDeleted, d.ResultTags, t.Revision
                FROM ReplicaDeletesV2 d JOIN ReplicaItems i ON i.Id = d.ItemId
                LEFT JOIN ReplicaTombstonesV2 t ON t.ItemId = i.Id
                """))
            using (var reader = seed.ExecuteReader())
                while (reader.Read())
                {
                    var id = Guid.Parse(reader.GetString(0));
                    seeds.Add((id, reader.GetInt64(1), false, reader.GetString(2)));
                    if (!reader.IsDBNull(3))
                        seeds.Add((id, reader.GetInt64(3), reader.GetInt64(4) != 0, reader.GetInt64(4) != 0 ? null : reader.GetString(5)));
                    if (!reader.IsDBNull(6))
                        seeds.Add((id, reader.GetInt64(6), true, null));
                }
            using (var historySeed = Command(tx, """
                SELECT ItemId, ResultRevision, ResultDeleted, ResultTags FROM ReplicaDeleteHistoryV2
                """))
            using (var reader = historySeed.ExecuteReader())
                while (reader.Read())
                    seeds.Add((Guid.Parse(reader.GetString(0)), reader.GetInt64(1), reader.GetInt64(2) != 0,
                        reader.GetInt64(2) != 0 ? null : reader.GetString(3)));
            using (var tombstoneSeed = Command(tx, """
                SELECT t.ItemId, t.Revision FROM ReplicaTombstonesV2 t
                WHERE EXISTS (SELECT 1 FROM ReplicaDeleteHistoryV2 h WHERE h.ItemId = t.ItemId)
                   OR EXISTS (SELECT 1 FROM ReplicaObservedRemoteV2 o WHERE o.ItemId = t.ItemId)
                """))
            using (var reader = tombstoneSeed.ExecuteReader())
                while (reader.Read())
                    seeds.Add((Guid.Parse(reader.GetString(0)), reader.GetInt64(1), true, null));
            foreach (var seed in seeds.OrderBy(x => x.Id).ThenBy(x => x.Revision))
                ObserveRemoteV2(tx, seed.Id, seed.Revision, seed.Deleted, seed.Tags, allowOlder: true);
            InstallReconciliationVersionTriggers(tx);
            tx.Commit();
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    // Never overwrite local work or a pending operation with a fresh server snapshot.
    public void Install(Guid itemId, long revision, string[] tags) => Locked(() => { RequireLegacy(); InstallCore(itemId, revision, tags); });
    public ReplicaItem? Read(Guid itemId) => Locked(() => ReadCore(itemId));
    public void Edit(Guid itemId, string[] tags) => Locked(() => EditCore(itemId, tags));
    public OfflineOperation? Prepare(Guid itemId) => Locked(() => { RequireLegacy(); return PrepareCore(itemId); });
    public void Applied(Guid itemId, Guid operationId, long revision, string[] serverTags) => Locked(() => { RequireLegacy(); AppliedCore(itemId, operationId, revision, serverTags); });
    public void Conflict(Guid itemId, Guid operationId, long remoteRevision, string[] serverTags) => Locked(() => { RequireLegacy(); ConflictCore(itemId, operationId, remoteRevision, serverTags); });
    public void Resolve(Guid operationId, string[] chosenTags) => Locked(() => ResolveCore(operationId, chosenTags, null));
    // Returns false if the displayed local tags are stale; neither the item nor conflict is changed.
    public bool TryResolve(Guid operationId, string[] expectedLocalTags, string[] chosenTags) =>
        Locked(() => ResolveCore(operationId, chosenTags, expectedLocalTags ?? throw new ArgumentNullException(nameof(expectedLocalTags))));
    public ReplicaConflict[] Conflicts() => Locked(ConflictsCore);
    public ReplicaItem[] List() => Locked(ListCore);
    // Missing state, including databases created by older prototypes, is incomplete.
    public bool InitialSnapshotComplete => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT InitialSnapshotComplete FROM ReplicaState WHERE Id = 1";
        return command.ExecuteScalar() is long value && value == 1;
    });
    public ReplicaMedia? ReadMedia(Guid itemId) => Locked(() => ReadMediaCore(itemId));
    public bool HasImportReceipt(Guid importId) => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT 1 FROM ReplicaImportReceipts WHERE ImportId = $import";
        command.Parameters.AddWithValue("$import", Id(importId));
        return command.ExecuteScalar() is not null;
    });
    public ReplicaNewItem[] NewItems() => Locked(NewItemsCore);
    public void MarkPublished(Guid itemId, Guid createOperationId) => Locked(() => MarkPublishedCore(itemId, createOperationId));

    // Staging primitive only: no response consumer or transport is wired to it.
    // V1 pending operations cannot be retried as V2: the server fingerprints
    // them differently, even when their other fields match.
    internal OfflineOperation? PrepareTagWriteV2(Guid itemId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        using (var mode = Command(tx, "SELECT 1 FROM ReplicaProtocolV2 WHERE Id = 1"))
            if (mode.ExecuteScalar() is null) throw new InvalidOperationException("V2 replica required.");
        var pending = Pending(tx, itemId);
        if (pending is not null)
        {
            using (var completed = Command(tx, "SELECT 1 FROM ReplicaManualTagApplicationsV2 WHERE OperationId = $op", ("$op", Id(pending.Id))))
                if (completed.ExecuteScalar() is not null)
                    throw new InvalidOperationException("Reconciled operation is retained pending separate retirement.");
            using var marker = Command(tx, "SELECT 1 FROM ReplicaTagWritesV2 WHERE OperationId = $op", ("$op", Id(pending.Id)));
            if (marker.ExecuteScalar() is null)
                throw new InvalidOperationException("Legacy pending operation requires reconciliation.");
            tx.Commit();
            return pending;
        }
        var item = Find(tx, itemId) ?? throw new KeyNotFoundException("Replica item not found.");
        if (item.ServerRevision < 1 || item.HasConflict || HasDelete(tx, itemId) || Tombstone(tx, itemId) is not null)
            throw new InvalidOperationException("Tag write blocked by unresolved work or tombstone.");
        using (var unpublished = Command(tx, "SELECT 1 FROM ReplicaNewItems WHERE ItemId = $item", ("$item", Id(itemId))))
            if (unpublished.ExecuteScalar() is not null)
                throw new InvalidOperationException("Publication outcome must be reconciled first.");
        // Keep a newer live observation intact: the server merges the immutable
        // original base against its current revision. Never rebase local work
        // merely because a newer snapshot was observed.
        using (var observed = Command(tx, "SELECT Deleted FROM ReplicaObservedRemoteV2 WHERE ItemId = $id", ("$id", Id(itemId))))
            if (observed.ExecuteScalar() is long deleted && deleted != 0)
                throw new InvalidOperationException("Tag write blocked by an observed tombstone.");
        ObserveRemoteV2(tx, itemId, item.ServerRevision, false, Encode(item.ServerTags), allowOlder: true);
        if (Equal(item.ServerTags, item.DesiredTags))
        {
            tx.Commit();
            return null;
        }
        var operation = new OfflineOperation(Guid.NewGuid(), itemId, item.ServerRevision, Encode(item.ServerTags), Encode(item.DesiredTags));
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(operation.Id)));
        Execute(tx, """
            INSERT INTO ReplicaPending (OperationId, ItemId, BaseRevision, BaseTags, SubmittedTags)
            VALUES ($op, $item, $revision, $base, $submitted)
            """, ("$op", Id(operation.Id)), ("$item", Id(itemId)), ("$revision", operation.BaseRevision),
            ("$base", operation.BaseValue), ("$submitted", operation.LocalValue));
        Execute(tx, "INSERT INTO ReplicaTagWritesV2 (OperationId) VALUES ($op)", ("$op", Id(operation.Id)));
        tx.Commit();
        return operation;
    });

    // This is a receipt, not completion: pending, item state, observations and
    // conflicts are left untouched. Even an old but authentic result must be
    // retained when a newer observation arrived while its response was lost.
    internal void RecordTagWriteReceiptV2(TagWriteReceiptV2 result) => Locked(() =>
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.OperationId == Guid.Empty || result.ItemId == Guid.Empty || result.BaseRevision < 1 ||
            result.Revision < result.BaseRevision || result.Status is not ("applied" or "conflict" or "deleted"))
            throw new InvalidDataException("Invalid tag receipt identity or status.");
        var baseline = Encode(result.Base);
        var local = Encode(result.Local);
        var remote = Encode(result.Remote);
        var value = Encode(result.Value);
        // Wire values must already be canonical, not merely normalize to the
        // same set: this makes duplicate comparison unambiguous.
        if (!Decode(baseline).SequenceEqual(result.Base, StringComparer.Ordinal) ||
            !Decode(local).SequenceEqual(result.Local, StringComparer.Ordinal) ||
            !Decode(remote).SequenceEqual(result.Remote, StringComparer.Ordinal) ||
            !Decode(value).SequenceEqual(result.Value, StringComparer.Ordinal))
            throw new InvalidDataException("Non-canonical tag receipt.");
        if ((result.Status == "deleted" && (result.Revision <= result.BaseRevision ||
                result.Remote.Length != 0 || result.Value.Length != 0)) ||
            (result.Status == "conflict" && result.Value.Length != 0) ||
            (result.Status == "applied" && result.Revision == result.BaseRevision && baseline != value))
            throw new InvalidDataException("Invalid tag receipt outcome.");
        if (result.Status == "applied")
        {
            var merged = ThreeWayMerge.Tags(result.Base, result.Local, result.Remote);
            // The server does not mutate or change spelling for a set-equal
            // no-op. Otherwise it persists the exact canonical merge.
            var expected = Equal(merged, result.Remote) ? result.Remote : merged;
            if (PotentialRenameConflict(result.Base, result.Local, result.Remote) || merged.Length > 100 ||
                !expected.SequenceEqual(result.Value, StringComparer.Ordinal))
                throw new InvalidDataException("Applied result does not match server merge semantics.");
        }
        if (result.Status == "conflict")
        {
            // A conflict needs a changed remote revision and one of the
            // server's actual conflict predicates. Reject it before immutable
            // insertion so a forged response cannot poison a later retry.
            var merged = ThreeWayMerge.Tags(result.Base, result.Local, result.Remote);
            if (result.Revision <= result.BaseRevision ||
                (!PotentialRenameConflict(result.Base, result.Local, result.Remote) && merged.Length <= 100))
                throw new InvalidDataException("Conflict result does not match server merge semantics.");
        }
        using var tx = _db.BeginTransaction();
        using (var mode = Command(tx, "SELECT 1 FROM ReplicaProtocolV2 WHERE Id = 1"))
            if (mode.ExecuteScalar() is null) throw new InvalidOperationException("V2 replica required.");
        using (var prior = Command(tx, """
            SELECT ItemId, BaseRevision, Status, Revision, BaseTags, LocalTags, RemoteTags, ValueTags
            FROM ReplicaTagWriteReceiptsV2 WHERE OperationId = $op
            """, ("$op", Id(result.OperationId))))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                if (reader.GetString(0) != Id(result.ItemId) || reader.GetInt64(1) != result.BaseRevision ||
                    reader.GetString(2) != result.Status || reader.GetInt64(3) != result.Revision ||
                    reader.GetString(4) != baseline || reader.GetString(5) != local ||
                    reader.GetString(6) != remote || reader.GetString(7) != value)
                    throw new InvalidDataException("Receipt differs from previously recorded outcome.");
                reader.Close();
                tx.Commit();
                return;
            }
        }
        var pending = Pending(tx, result.ItemId);
        if (pending is null || pending.Id != result.OperationId || pending.BaseRevision != result.BaseRevision ||
            !StringComparer.Ordinal.Equals(pending.BaseValue, baseline) || !StringComparer.Ordinal.Equals(pending.LocalValue, local))
            throw new InvalidOperationException("Receipt does not match pending operation.");
        using (var marker = Command(tx, "SELECT 1 FROM ReplicaTagWritesV2 WHERE OperationId = $op", ("$op", Id(result.OperationId))))
            if (marker.ExecuteScalar() is null) throw new InvalidOperationException("Pending operation is not a V2 tag write.");

        var deleted = result.Status == "deleted";
        var liveTags = result.Status == "applied" ? value : remote;
        using (var observation = Command(tx, "SELECT Revision, Deleted, Tags FROM ReplicaObservedRemoteV2 WHERE ItemId = $id", ("$id", Id(result.ItemId))))
        using (var reader = observation.ExecuteReader())
        {
            if (reader.Read())
            {
                var observedRevision = reader.GetInt64(0);
                var observedDeleted = reader.GetInt64(1) != 0;
                if ((observedDeleted && !deleted && result.Revision >= observedRevision) ||
                    (deleted && !observedDeleted && result.Revision <= observedRevision) ||
                    (deleted && observedDeleted && result.Revision != observedRevision) ||
                    (result.Revision == observedRevision &&
                        (deleted != observedDeleted || (!deleted && !Equal(Decode(reader.GetString(2)), Decode(liveTags))))))
                    throw new InvalidDataException("Receipt contradicts a durable remote observation.");
            }
        }
        var tombstone = Tombstone(tx, result.ItemId);
        if (tombstone is not null &&
            (deleted ? result.Revision != tombstone.Value : result.Revision >= tombstone.Value))
            throw new InvalidDataException("Receipt contradicts a durable tombstone.");

        Execute(tx, """
            INSERT INTO ReplicaTagWriteReceiptsV2
                (OperationId, ItemId, BaseRevision, Status, Revision, BaseTags, LocalTags, RemoteTags, ValueTags)
            VALUES ($op, $item, $baseRevision, $status, $revision, $base, $local, $remote, $value)
            """, ("$op", Id(result.OperationId)), ("$item", Id(result.ItemId)), ("$baseRevision", result.BaseRevision),
            ("$status", result.Status), ("$revision", result.Revision), ("$base", baseline),
            ("$local", local), ("$remote", remote), ("$value", value));
        tx.Commit();
    });

    internal TagWriteReceiptV2? ReadTagWriteReceiptV2(Guid operationId) => Locked(() =>
    {
        using var query = _db.CreateCommand();
        query.CommandText = """
            SELECT ItemId, BaseRevision, Status, Revision, BaseTags, LocalTags, RemoteTags, ValueTags
            FROM ReplicaTagWriteReceiptsV2 WHERE OperationId = $op
            """;
        query.Parameters.AddWithValue("$op", Id(operationId));
        using var reader = query.ExecuteReader();
        return reader.Read()
            ? new TagWriteReceiptV2(operationId, Guid.Parse(reader.GetString(0)), reader.GetInt64(1),
                reader.GetString(2), reader.GetInt64(3), Decode(reader.GetString(4)), Decode(reader.GetString(5)),
                Decode(reader.GetString(6)), Decode(reader.GetString(7)))
            : null;
    });

    // Stage 1 captures values plus a database-wide mutation version. Duplicate
    // evidence is durable, not necessarily fresh. Decision application must
    // revalidate state in its own transaction.
    internal TagReconciliationSnapshotV2 InspectTagReconciliationV2(Guid itemId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        var snapshot = BuildTagReconciliationSnapshotV2(tx, itemId);
        tx.Commit();
        return snapshot;
    });

    internal bool CaptureTagReconciliationV2(Guid checkpointId, TagReconciliationSnapshotV2 expected) => Locked(() =>
    {
        if (checkpointId == Guid.Empty) throw new ArgumentException("Checkpoint ID is required.", nameof(checkpointId));
        ArgumentNullException.ThrowIfNull(expected);
        if (expected.Item is null) throw new ArgumentException("Snapshot item is required.", nameof(expected));
        if (!StringComparer.Ordinal.Equals(expected.AccountId, AccountId) || expected.ReplicaId != ReplicaId)
            throw new InvalidOperationException("Checkpoint belongs to another account or replica.");
        var payload = JsonSerializer.Serialize(expected);
        using var tx = _db.BeginTransaction();
        using (var prior = Command(tx, "SELECT ItemId, Snapshot FROM ReplicaTagReconciliationCheckpointsV2 WHERE CheckpointId = $id",
            ("$id", Id(checkpointId))))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                if (reader.GetString(0) != Id(expected.Item.Id) || !SameCheckpointEvidence(reader.GetString(1), payload))
                    throw new InvalidOperationException("Checkpoint ID already has different evidence.");
                reader.Close();
                tx.Commit();
                return true;
            }
        }
        var current = BuildTagReconciliationSnapshotV2(tx, expected.Item.Id);
        if (!StringComparer.Ordinal.Equals(payload, JsonSerializer.Serialize(current))) return false;
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(checkpointId)));
        Execute(tx, "INSERT INTO ReplicaTagReconciliationCheckpointsV2 (CheckpointId, ItemId, Snapshot) VALUES ($id, $item, $snapshot)",
            ("$id", Id(checkpointId)), ("$item", Id(expected.Item.Id)), ("$snapshot", payload));
        tx.Commit();
        return true;
    });

    private static bool SameCheckpointEvidence(string stored, string expected)
    {
        if (StringComparer.Ordinal.Equals(stored, expected)) return true;
        // Identity-bearing checkpoints written before the version field was
        // added deserialize with Version == 0. Normalize only that old format
        // for retry comparison; it remains ineligible for new decisions.
        using var document = JsonDocument.Parse(stored);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            document.RootElement.TryGetProperty(nameof(TagReconciliationSnapshotV2.Version), out _))
            return false;
        var old = JsonSerializer.Deserialize<TagReconciliationSnapshotV2>(stored);
        return old is not null && old.Version == 0 &&
            StringComparer.Ordinal.Equals(JsonSerializer.Serialize(old), expected);
    }

    internal TagReconciliationSnapshotV2? ReadTagReconciliationV2(Guid checkpointId) => Locked(() =>
    {
        using var query = _db.CreateCommand();
        query.CommandText = "SELECT Snapshot FROM ReplicaTagReconciliationCheckpointsV2 WHERE CheckpointId = $id";
        query.Parameters.AddWithValue("$id", Id(checkpointId));
        var json = (string?)query.ExecuteScalar();
        return json is null ? null : JsonSerializer.Deserialize<TagReconciliationSnapshotV2>(json)
            ?? throw new InvalidDataException("Invalid reconciliation checkpoint.");
    });

    private TagReconciliationSnapshotV2 BuildTagReconciliationSnapshotV2(SqliteTransaction tx, Guid itemId)
    {
        using (var mode = Command(tx, "SELECT 1 FROM ReplicaProtocolV2 WHERE Id = 1"))
            if (mode.ExecuteScalar() is null) throw new InvalidOperationException("V2 replica required.");
        var item = Find(tx, itemId) ?? throw new KeyNotFoundException("Replica item not found.");
        ReplicaObservedRemoteV2? observed = null;
        using (var command = Command(tx, """
            SELECT o.Revision, o.Deleted, o.Tags, m.MediaJson
            FROM ReplicaObservedRemoteV2 o LEFT JOIN ReplicaObservedMediaV2 m
                ON m.ItemId = o.ItemId AND m.Revision = o.Revision WHERE o.ItemId = $id
            """, ("$id", Id(itemId))))
        using (var reader = command.ExecuteReader())
            if (reader.Read())
                observed = new(itemId, reader.GetInt64(0), reader.GetInt64(1) != 0,
                    reader.IsDBNull(2) ? null : Decode(reader.GetString(2)), !reader.IsDBNull(3),
                    reader.IsDBNull(3) ? null : JsonSerializer.Deserialize<ReplicaMedia>(reader.GetString(3)));
        var receipts = new List<TagWriteReceiptV2>();
        using (var command = Command(tx, """
            SELECT OperationId, BaseRevision, Status, Revision, BaseTags, LocalTags, RemoteTags, ValueTags
            FROM ReplicaTagWriteReceiptsV2 WHERE ItemId = $id ORDER BY OperationId
            """, ("$id", Id(itemId))))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                receipts.Add(new(Guid.Parse(reader.GetString(0)), itemId, reader.GetInt64(1), reader.GetString(2),
                    reader.GetInt64(3), Decode(reader.GetString(4)), Decode(reader.GetString(5)),
                    Decode(reader.GetString(6)), Decode(reader.GetString(7))));
        var conflicts = new List<ReplicaConflict>();
        using (var command = Command(tx, """
            SELECT OperationId, RemoteRevision, BaseTags, SubmittedTags, LocalTags, RemoteTags, Resolved
            FROM ReplicaConflicts WHERE ItemId = $id ORDER BY OperationId
            """, ("$id", Id(itemId))))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                conflicts.Add(new(Guid.Parse(reader.GetString(0)), itemId, reader.GetInt64(1), Decode(reader.GetString(2)),
                    Decode(reader.GetString(3)), Decode(reader.GetString(4)), Decode(reader.GetString(5)), reader.GetInt64(6) != 0));
        string? activeDelete;
        using (var command = Command(tx, """
            SELECT json_object('operationId', OperationId, 'baseRevision', BaseRevision, 'status', Status,
                'resultRevision', ResultRevision, 'resultDeleted', ResultDeleted, 'resultTags', ResultTags)
            FROM ReplicaDeletesV2 WHERE ItemId = $id
            """, ("$id", Id(itemId))))
            activeDelete = (string?)command.ExecuteScalar();
        using var version = Command(tx, "SELECT Version FROM ReplicaTagReconciliationVersionV2 WHERE Id = 1");
        return new(AccountId, ReplicaId, (long)(version.ExecuteScalar() ?? throw new InvalidDataException("Missing reconciliation version.")),
            item, observed, Tombstone(tx, itemId), Pending(tx, itemId), receipts.ToArray(), conflicts.ToArray(), activeDelete);
    }

    private void InstallReconciliationVersionTriggers(SqliteTransaction tx)
    {
        var names = new List<string>();
        using (var query = Command(tx, "SELECT name FROM sqlite_master WHERE type = 'table' AND name GLOB 'Replica*' ORDER BY name"))
        using (var reader = query.ExecuteReader())
            while (reader.Read()) names.Add(reader.GetString(0));
        var excluded = new HashSet<string>(StringComparer.Ordinal)
        {
            "ReplicaTagReconciliationVersionV2", "ReplicaTagReconciliationCheckpointsV2",
            "ReplicaManualTagDecisionsV2", "ReplicaManualTagApplicationsV2", "ReplicaOperationIds"
        };
        foreach (var name in names.Where(x => !excluded.Contains(x)))
        {
            var quoted = "\"" + name.Replace("\"", "\"\"") + "\"";
            foreach (var action in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                var trigger = "\"ReconcileVersion_" + action + "_" + name.Replace("\"", "\"\"") + "\"";
                Execute(tx, $"CREATE TRIGGER IF NOT EXISTS {trigger} AFTER {action} ON {quoted} " +
                    "BEGIN UPDATE ReplicaTagReconciliationVersionV2 SET Version = Version + 1 WHERE Id = 1; END;");
            }
        }
    }

    // A decision contains the exact user's chosen tags, not an automatic merge.
    // Capturing it does not change item, outbox, receipt or observation.
    internal bool StageManualTagDecisionV2(Guid decisionId, Guid checkpointId, string[] chosenTags) => Locked(() =>
    {
        if (decisionId == Guid.Empty || checkpointId == Guid.Empty) throw new ArgumentException("Decision and checkpoint IDs are required.");
        var chosen = Encode(chosenTags);
        using var tx = _db.BeginTransaction();
        using (var prior = Command(tx, "SELECT CheckpointId, ChosenTags FROM ReplicaManualTagDecisionsV2 WHERE DecisionId = $id",
            ("$id", Id(decisionId))))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                if (reader.GetString(0) != Id(checkpointId) || reader.GetString(1) != chosen)
                    throw new InvalidOperationException("Decision ID already has another choice.");
                reader.Close();
                tx.Commit();
                return true;
            }
        }
        var snapshot = LoadManualTagCheckpoint(tx, checkpointId);
        var current = BuildTagReconciliationSnapshotV2(tx, snapshot.Item.Id);
        if (!StringComparer.Ordinal.Equals(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(current))) return false;
        var operation = RequireManualTagLiveState(tx, current);
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(decisionId)));
        Execute(tx, """
            INSERT INTO ReplicaManualTagDecisionsV2 (DecisionId, CheckpointId, OperationId, ItemId, ChosenTags)
            VALUES ($id, $checkpoint, $op, $item, $chosen)
            """, ("$id", Id(decisionId)), ("$checkpoint", Id(checkpointId)), ("$op", Id(operation.Id)),
            ("$item", Id(current.Item.Id)), ("$chosen", chosen));
        tx.Commit();
        return true;
    });

    internal ManualTagDecisionV2? ReadManualTagDecisionV2(Guid decisionId) => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT CheckpointId, OperationId, ItemId, ChosenTags FROM ReplicaManualTagDecisionsV2 WHERE DecisionId = $id";
        command.Parameters.AddWithValue("$id", Id(decisionId));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new ManualTagDecisionV2(decisionId, Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)),
            Guid.Parse(reader.GetString(2)), Decode(reader.GetString(3))) : null;
    });

    // No physical removal: even after applying the choice, pending and receipt
    // remain untouched. That operation is blocked from retransmission until a
    // separate, explicitly designed outbox-retirement stage exists.
    internal bool ApplyManualTagDecisionV2(Guid decisionId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        Guid checkpointId, operationId, itemId;
        string chosen;
        using (var command = Command(tx, "SELECT CheckpointId, OperationId, ItemId, ChosenTags FROM ReplicaManualTagDecisionsV2 WHERE DecisionId = $id",
            ("$id", Id(decisionId))))
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read()) throw new InvalidOperationException("Manual tag decision not found.");
            checkpointId = Guid.Parse(reader.GetString(0));
            operationId = Guid.Parse(reader.GetString(1));
            itemId = Guid.Parse(reader.GetString(2));
            chosen = reader.GetString(3);
        }
        using (var prior = Command(tx, "SELECT 1 FROM ReplicaManualTagApplicationsV2 WHERE DecisionId = $id", ("$id", Id(decisionId))))
            if (prior.ExecuteScalar() is not null) { tx.Commit(); return true; }
        using (var other = Command(tx, "SELECT 1 FROM ReplicaManualTagApplicationsV2 WHERE OperationId = $op", ("$op", Id(operationId))))
            if (other.ExecuteScalar() is not null) throw new InvalidOperationException("Operation already has an applied manual decision.");
        var snapshot = LoadManualTagCheckpoint(tx, checkpointId);
        if (snapshot.Item.Id != itemId || snapshot.Pending?.Id != operationId)
            throw new InvalidDataException("Decision disagrees with checkpoint.");
        var current = BuildTagReconciliationSnapshotV2(tx, itemId);
        if (!StringComparer.Ordinal.Equals(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(current))) return false;
        var pending = RequireManualTagLiveState(tx, current);
        if (pending.Id != operationId) throw new InvalidOperationException("Pending operation changed.");
        var observed = current.Observed!;
        Execute(tx, """
            UPDATE ReplicaItems SET Revision = $revision, ServerTags = $remote, DesiredTags = $chosen WHERE Id = $item
            """, ("$revision", observed.Revision), ("$remote", Encode(observed.Tags!)),
            ("$chosen", chosen), ("$item", Id(itemId)));
        Execute(tx, "INSERT INTO ReplicaManualTagApplicationsV2 (DecisionId, OperationId) VALUES ($id, $op)",
            ("$id", Id(decisionId)), ("$op", Id(operationId)));
        tx.Commit();
        return true;
    });

    private TagReconciliationSnapshotV2 LoadManualTagCheckpoint(SqliteTransaction tx, Guid checkpointId)
    {
        using var query = Command(tx, "SELECT Snapshot FROM ReplicaTagReconciliationCheckpointsV2 WHERE CheckpointId = $id",
            ("$id", Id(checkpointId)));
        var json = (string?)query.ExecuteScalar() ?? throw new InvalidOperationException("Checkpoint not found.");
        var snapshot = JsonSerializer.Deserialize<TagReconciliationSnapshotV2>(json) ?? throw new InvalidDataException("Invalid checkpoint.");
        if (!StringComparer.Ordinal.Equals(snapshot.AccountId, AccountId) || snapshot.ReplicaId != ReplicaId || snapshot.Version < 1)
            throw new InvalidOperationException("Checkpoint is not bound to this replica and version.");
        return snapshot;
    }

    private OfflineOperation RequireManualTagLiveState(SqliteTransaction tx, TagReconciliationSnapshotV2 snapshot)
    {
        var pending = snapshot.Pending ?? throw new InvalidOperationException("No pending tag operation.");
        var receipt = snapshot.Receipts.SingleOrDefault(x => x.OperationId == pending.Id)
            ?? throw new InvalidOperationException("Pending tag operation has no receipt.");
        var merged = ThreeWayMerge.Tags(receipt.Base, receipt.Local, receipt.Remote);
        var renameConflict = PotentialRenameConflict(receipt.Base, receipt.Local, receipt.Remote);
        var appliedExpected = Equal(merged, receipt.Remote) ? receipt.Remote : merged;
        if (receipt.ItemId != pending.ItemId || receipt.BaseRevision != pending.BaseRevision ||
            Encode(receipt.Base) != pending.BaseValue || Encode(receipt.Local) != pending.LocalValue ||
            receipt.Revision < pending.BaseRevision ||
            (receipt.Status == "applied" && (renameConflict || merged.Length > 100 ||
                !appliedExpected.SequenceEqual(receipt.Value, StringComparer.Ordinal) ||
                (receipt.Revision == pending.BaseRevision && Encode(receipt.Value) != pending.BaseValue))) ||
            (receipt.Status == "conflict" && (receipt.Revision <= pending.BaseRevision || receipt.Value.Length != 0 ||
                (!renameConflict && merged.Length <= 100))) ||
            receipt.Status is not ("applied" or "conflict"))
            throw new InvalidDataException("Pending receipt failed semantic revalidation.");
        if (snapshot.TombstoneRevision is not null || snapshot.Observed is not { Deleted: false, Tags: not null } observed ||
            observed.Revision <= receipt.Revision ||
            snapshot.Item.HasConflict || snapshot.Conflicts.Any(x => !x.Resolved) || snapshot.ActiveDelete is not null ||
            snapshot.Item.ServerRevision != pending.BaseRevision || !Equal(snapshot.Item.ServerTags, Decode(pending.BaseValue)))
            throw new InvalidOperationException("State is not a blocked tag receipt against a newer live observation.");
        using (var marker = Command(tx, "SELECT 1 FROM ReplicaTagWritesV2 WHERE OperationId = $op", ("$op", Id(pending.Id))))
            if (marker.ExecuteScalar() is null) throw new InvalidOperationException("Pending V2 tag marker not found.");
        using (var applied = Command(tx, "SELECT 1 FROM ReplicaTagWriteApplicationsV2 WHERE OperationId = $op", ("$op", Id(pending.Id))))
            if (applied.ExecuteScalar() is not null) throw new InvalidOperationException("Receipt was already applied.");
        using (var manual = Command(tx, "SELECT 1 FROM ReplicaManualTagApplicationsV2 WHERE OperationId = $op", ("$op", Id(pending.Id))))
            if (manual.ExecuteScalar() is not null) throw new InvalidOperationException("Manual decision already applied.");
        return pending;
    }

    // Conservative application: a result superseded by a newer observation or
    // tombstone is left pending for explicit reconciliation. No work is discarded.
    // "blocked" is not a committed completion and can be retried.
    internal string ApplyTagWriteReceiptV2(Guid operationId)
    {
        var receipt = ReadTagWriteReceiptV2(operationId) ?? throw new InvalidOperationException("Receipt not found.");
        // Revalidate even receipts written by earlier experimental versions.
        RecordTagWriteReceiptV2(receipt);
        return Locked(() =>
        {
            using var tx = _db.BeginTransaction();
            using (var prior = Command(tx, "SELECT Outcome FROM ReplicaTagWriteApplicationsV2 WHERE OperationId = $op", ("$op", Id(operationId))))
            {
                if (prior.ExecuteScalar() is string previous)
                {
                    tx.Commit();
                    return previous;
                }
            }
            using (var manual = Command(tx, "SELECT 1 FROM ReplicaManualTagApplicationsV2 WHERE OperationId = $op", ("$op", Id(operationId))))
                if (manual.ExecuteScalar() is not null) return "blocked";
            var pending = Pending(tx, receipt.ItemId);
            if (pending is null || pending.Id != operationId || pending.BaseRevision != receipt.BaseRevision ||
                pending.BaseValue != Encode(receipt.Base) || pending.LocalValue != Encode(receipt.Local))
                throw new InvalidOperationException("Receipt has no matching pending operation.");
            using (var marker = Command(tx, "SELECT 1 FROM ReplicaTagWritesV2 WHERE OperationId = $op", ("$op", Id(operationId))))
                if (marker.ExecuteScalar() is null) throw new InvalidOperationException("V2 tag marker not found.");
            var item = Find(tx, receipt.ItemId) ?? throw new InvalidOperationException("Receipt item not found.");
            if (item.HasConflict || HasDelete(tx, receipt.ItemId) ||
                item.ServerRevision != pending.BaseRevision || !Equal(item.ServerTags, receipt.Base))
                return "blocked";
            var tombstone = Tombstone(tx, receipt.ItemId);
            long observedRevision = 0;
            bool observedDeleted = false;
            using (var observation = Command(tx, "SELECT Revision, Deleted FROM ReplicaObservedRemoteV2 WHERE ItemId = $id",
                ("$id", Id(receipt.ItemId))))
            using (var reader = observation.ExecuteReader())
                if (reader.Read()) { observedRevision = reader.GetInt64(0); observedDeleted = reader.GetInt64(1) != 0; }
            if (observedRevision > receipt.Revision ||
                (receipt.Status != "deleted" && (tombstone is not null || observedDeleted)))
                return "blocked";

            string outcome;
            if (receipt.Status == "deleted")
            {
                if (tombstone is not null && tombstone != receipt.Revision) return "blocked";
                ObserveRemoteV2(tx, receipt.ItemId, receipt.Revision, true, null, allowOlder: false);
                Execute(tx, """
                    INSERT INTO ReplicaTombstonesV2 (ItemId, Revision) VALUES ($id, $revision)
                    ON CONFLICT(ItemId) DO UPDATE SET Revision = $revision
                    """, ("$id", Id(receipt.ItemId)), ("$revision", receipt.Revision));
                outcome = "deleted";
            }
            else
            {
                var serverTags = receipt.Status == "applied" ? receipt.Value : receipt.Remote;
                ObserveRemoteV2(tx, receipt.ItemId, receipt.Revision, false, Encode(serverTags), allowOlder: false);
                if (receipt.Status == "conflict")
                {
                    SaveConflict(tx, pending, receipt.Revision, receipt.Base, item.DesiredTags, serverTags);
                    outcome = "conflict";
                }
                else if (PotentialRenameConflict(receipt.Local, item.DesiredTags, serverTags))
                {
                    SaveConflict(tx, pending, receipt.Revision, receipt.Local, item.DesiredTags, serverTags);
                    outcome = "conflict";
                }
                else
                {
                    var desired = ThreeWayMerge.Tags(receipt.Local, item.DesiredTags, serverTags);
                    // A merge of two valid sets may exceed the local tag limit.
                    // Preserve it as a conflict rather than failing or losing edits.
                    if (desired.Length > 100)
                    {
                        SaveConflict(tx, pending, receipt.Revision, receipt.Local, item.DesiredTags, serverTags);
                        outcome = "conflict";
                    }
                    else
                    {
                        Execute(tx, "UPDATE ReplicaItems SET Revision = $revision, ServerTags = $remote, DesiredTags = $desired WHERE Id = $id",
                            ("$revision", receipt.Revision), ("$remote", Encode(serverTags)), ("$desired", Encode(desired)),
                            ("$id", Id(receipt.ItemId)));
                        outcome = "applied";
                    }
                }
            }
            Execute(tx, "INSERT INTO ReplicaTagWriteApplicationsV2 (OperationId, ItemId, Outcome) VALUES ($op, $item, $outcome)",
                ("$op", Id(operationId)), ("$item", Id(receipt.ItemId)), ("$outcome", outcome));
            if (Execute(tx, "DELETE FROM ReplicaTagWritesV2 WHERE OperationId = $op", ("$op", Id(operationId))) != 1 ||
                Execute(tx, "DELETE FROM ReplicaPending WHERE OperationId = $op", ("$op", Id(operationId))) != 1)
                throw new InvalidOperationException("Pending operation changed during completion.");
            tx.Commit();
            return outcome;
        });
    }

    // Internal staging only. Existing local work must be reconciled first. Subsequent
    // edits are retained even if the request has already reached the server.
    public ReplicaDeleteV2 PrepareDeleteV2(Guid itemId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        using (var mode = Command(tx, "SELECT 1 FROM ReplicaProtocolV2 WHERE Id = 1"))
            if (mode.ExecuteScalar() is null) throw new InvalidOperationException("V2 replica required.");
        using (var existing = Command(tx, "SELECT OperationId, BaseRevision, Status FROM ReplicaDeletesV2 WHERE ItemId = $item", ("$item", Id(itemId))))
        using (var reader = existing.ExecuteReader())
        {
            if (reader.Read())
            {
                if (!reader.IsDBNull(2)) throw new InvalidOperationException("Delete outcome requires reconciliation.");
                var request = new ReplicaDeleteV2(Guid.Parse(reader.GetString(0)), itemId, reader.GetInt64(1));
                reader.Close();
                tx.Commit();
                return request;
            }
        }
        var item = Find(tx, itemId) ?? throw new KeyNotFoundException("Replica item not found.");
        if (item.ServerRevision < 1 || item.HasConflict || !Equal(item.ServerTags, item.DesiredTags)
            || Pending(tx, itemId) is not null || Tombstone(tx, itemId) is not null)
            throw new InvalidOperationException("Cannot delete an item with unresolved local work or a tombstone.");
        using (var unpublished = Command(tx, "SELECT 1 FROM ReplicaNewItems WHERE ItemId = $item", ("$item", Id(itemId))))
            if (unpublished.ExecuteScalar() is not null) throw new InvalidOperationException("Publication outcome must be reconciled first.");
        var result = new ReplicaDeleteV2(Guid.NewGuid(), itemId, item.ServerRevision);
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(result.OperationId)));
        Execute(tx, "INSERT INTO ReplicaDeletesV2 (OperationId, ItemId, BaseRevision) VALUES ($op, $item, $base)",
            ("$op", Id(result.OperationId)), ("$item", Id(itemId)), ("$base", result.BaseRevision));
        ObserveRemoteV2(tx, itemId, item.ServerRevision, false, Encode(item.ServerTags), allowOlder: false);
        tx.Commit();
        return result;
    });

    public ReplicaDeleteV2[] PendingDeletesV2() => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT OperationId, ItemId, BaseRevision FROM ReplicaDeletesV2 WHERE Status IS NULL ORDER BY ItemId";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaDeleteV2>();
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2)));
        return result.ToArray();
    });

    public void CompleteDeleteV2(ReplicaDeleteResultV2 result) => Locked(() =>
    {
        ArgumentNullException.ThrowIfNull(result);
        var tags = Encode(result.Tags);
        using var tx = _db.BeginTransaction();
        using (var history = Command(tx, "SELECT ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags FROM ReplicaDeleteHistoryV2 WHERE OperationId = $op", ("$op", Id(result.OperationId))))
        using (var stored = history.ExecuteReader())
        {
            if (stored.Read())
            {
                if (stored.GetString(0) != Id(result.ItemId) || stored.GetInt64(1) != result.BaseRevision ||
                    stored.GetString(2) != result.Status || stored.GetInt64(3) != result.Revision ||
                    (stored.GetInt64(4) != 0) != result.Deleted || stored.GetString(5) != tags)
                    throw new InvalidOperationException("Delete outcome changed.");
                stored.Close();
                using (var active = Command(tx, """
                    SELECT 1 FROM ReplicaDeletesV2 WHERE OperationId = $op AND
                        (ItemId IS NOT $item OR BaseRevision IS NOT $base OR Status IS NOT $status
                        OR ResultRevision IS NOT $revision OR ResultDeleted IS NOT $deleted OR ResultTags IS NOT $tags)
                    """, ("$op", Id(result.OperationId)), ("$item", Id(result.ItemId)), ("$base", result.BaseRevision),
                    ("$status", result.Status), ("$revision", result.Revision), ("$deleted", result.Deleted ? 1 : 0), ("$tags", tags)))
                    if (active.ExecuteScalar() is not null) throw new InvalidDataException("Delete history disagrees with active outcome.");
                if (HasDelete(tx, result.ItemId) || HasObservedRemoteV2(tx, result.ItemId))
                    ObserveRemoteV2(tx, result.ItemId, result.Revision, result.Deleted, result.Deleted ? null : tags, allowOlder: true);
                tx.Commit();
                return;
            }
        }
        using var query = Command(tx, "SELECT ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags FROM ReplicaDeletesV2 WHERE OperationId = $op", ("$op", Id(result.OperationId)));
        using var reader = query.ExecuteReader();
        if (!reader.Read() || reader.GetString(0) != Id(result.ItemId) || reader.GetInt64(1) != result.BaseRevision)
            throw new InvalidOperationException("Unexpected delete acknowledgement.");
        if (!reader.IsDBNull(2))
        {
            if (reader.GetString(2) != result.Status || reader.GetInt64(3) != result.Revision ||
                (reader.GetInt64(4) != 0) != result.Deleted || reader.GetString(5) != tags)
                throw new InvalidOperationException("Delete outcome changed.");
            reader.Close();
            ObserveRemoteV2(tx, result.ItemId, result.Revision, result.Deleted, result.Deleted ? null : tags, allowOlder: true);
            // A legacy process may have completed the active row after this
            // instance migrated. Repair history in the same transaction.
            Execute(tx, """
                INSERT INTO ReplicaDeleteHistoryV2 (OperationId, ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags)
                VALUES ($op, $item, $base, $status, $revision, $deleted, $tags)
                """, ("$op", Id(result.OperationId)), ("$item", Id(result.ItemId)), ("$base", result.BaseRevision),
                ("$status", result.Status), ("$revision", result.Revision), ("$deleted", result.Deleted ? 1 : 0), ("$tags", tags));
            tx.Commit();
            return;
        }
        reader.Close();
        if (result.Status == "applied")
        {
            if (!result.Deleted || result.BaseRevision == long.MaxValue || result.Revision != result.BaseRevision + 1)
                throw new InvalidDataException("Invalid applied deletion.");
            var item = Find(tx, result.ItemId) ?? throw new InvalidDataException("Delete item missing.");
            if (item.ServerRevision != result.BaseRevision || !Equal(item.ServerTags, Decode(tags)))
                throw new InvalidDataException("Delete outcome disagrees with base.");
        }
        else if (result.Status != "conflict" || result.Revision <= result.BaseRevision)
            throw new InvalidDataException("Invalid deletion conflict.");
        var tombstone = Tombstone(tx, result.ItemId);
        if (result.Deleted)
        {
            if (tombstone is not null && tombstone != result.Revision)
                throw new InvalidDataException("Deletion disagrees with tombstone.");
            Execute(tx, "INSERT OR IGNORE INTO ReplicaTombstonesV2 (ItemId, Revision) VALUES ($item, $revision)",
                ("$item", Id(result.ItemId)), ("$revision", result.Revision));
        }
        else if (tombstone is not null && tombstone <= result.Revision)
            throw new InvalidDataException("Live conflict disagrees with tombstone.");
        ObserveRemoteV2(tx, result.ItemId, result.Revision, result.Deleted, result.Deleted ? null : tags, allowOlder: true);
        Execute(tx, "UPDATE ReplicaDeletesV2 SET Status = $status, ResultRevision = $revision, ResultDeleted = $deleted, ResultTags = $tags WHERE OperationId = $op",
            ("$status", result.Status), ("$revision", result.Revision), ("$deleted", result.Deleted ? 1 : 0), ("$tags", tags), ("$op", Id(result.OperationId)));
        Execute(tx, """
            INSERT INTO ReplicaDeleteHistoryV2 (OperationId, ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags)
            VALUES ($op, $item, $base, $status, $revision, $deleted, $tags)
            """, ("$op", Id(result.OperationId)), ("$item", Id(result.ItemId)), ("$base", result.BaseRevision),
            ("$status", result.Status), ("$revision", result.Revision), ("$deleted", result.Deleted ? 1 : 0), ("$tags", tags));
        tx.Commit();
    });

    public ReplicaDeleteResultV2[] DeleteResultsV2() => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT OperationId, ItemId, BaseRevision, Status, ResultRevision, ResultDeleted, ResultTags FROM ReplicaDeleteHistoryV2 ORDER BY ItemId, OperationId";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaDeleteResultV2>();
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2),
            reader.GetString(3), reader.GetInt64(4), reader.GetInt64(5) != 0, Decode(reader.GetString(6))));
        return result.ToArray();
    });

    public ReplicaObservedRemoteV2? ObservedRemoteV2(Guid itemId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        using var command = Command(tx, """
            SELECT o.Revision, o.Deleted, o.Tags, m.MediaJson
            FROM ReplicaObservedRemoteV2 o LEFT JOIN ReplicaObservedMediaV2 m
              ON m.ItemId = o.ItemId AND m.Revision = o.Revision WHERE o.ItemId = $id
            """, ("$id", Id(itemId)));
        using var reader = command.ExecuteReader();
        var result = reader.Read() ? new ReplicaObservedRemoteV2(itemId, reader.GetInt64(0), reader.GetInt64(1) != 0,
            reader.IsDBNull(2) ? null : Decode(reader.GetString(2)), !reader.IsDBNull(3),
            reader.IsDBNull(3) ? null : JsonSerializer.Deserialize<ReplicaMedia>(reader.GetString(3))) : null;
        reader.Close();
        tx.Commit();
        return result;
    });

    // Staging is a local CAS, not an application of the decision. Replaying a
    // persisted ID returns its original success even if state has since changed.
    public bool TryStageDeleteDecisionV2(ReplicaDeleteDecisionV2 decision) => Locked(() =>
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.DecisionId == Guid.Empty || decision.ConflictOperationId == Guid.Empty ||
            decision.ResolutionOperationId == Guid.Empty || decision.ItemId == Guid.Empty ||
            decision.DecisionId == decision.ResolutionOperationId ||
            decision.Choice is not ("keep" or "delete-latest" or "manual-keep") || decision.RemoteRevision < 1 ||
            decision.RemoteDeleted || decision.RemoteTags is null || decision.LocalTags is null ||
            (decision.Choice == "manual-keep" ? decision.ChosenTags is null : decision.ChosenTags is not null) ||
            (decision.RemoteMedia is not null && decision.RemoteMedia.ItemId != decision.ItemId))
            throw new ArgumentException("Invalid or unsupported deletion decision.", nameof(decision));
        // Validate limits without normalizing the exact observed arrays.
        _ = Encode(decision.LocalTags);
        _ = Encode(decision.RemoteTags);
        var payload = JsonSerializer.Serialize(decision);
        var frozen = JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(payload)!;
        if (frozen.LocalTags is null || frozen.RemoteTags is null)
            throw new ArgumentException("Invalid decision tags.", nameof(decision));
        _ = Encode(frozen.LocalTags);
        _ = Encode(frozen.RemoteTags);
        if (frozen.Choice == "manual-keep" &&
            (frozen.ChosenTags is null || !Decode(Encode(frozen.ChosenTags)).SequenceEqual(frozen.ChosenTags, StringComparer.Ordinal)))
            throw new ArgumentException("Chosen tags must be valid and canonical.", nameof(decision));
        using var tx = _db.BeginTransaction();
        using (var prior = Command(tx, "SELECT Payload FROM ReplicaDeleteDecisionsV2 WHERE DecisionId = $id", ("$id", Id(frozen.DecisionId))))
        {
            var old = (string?)prior.ExecuteScalar();
            if (old is not null)
            {
                // Older payloads have no ChosenTags property; deserialize them
                // with its null default before comparing the complete payload.
                var priorPayload = JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(old)
                    ?? throw new InvalidDataException("Invalid staged deletion decision.");
                if (JsonSerializer.Serialize(priorPayload) != payload)
                    throw new InvalidOperationException("Decision id was already used with different content.");
                tx.Commit();
                return true;
            }
        }
        using (var conflict = Command(tx, """
            SELECT 1 FROM ReplicaDeletesV2 d
            JOIN ReplicaDeleteHistoryV2 h ON h.OperationId = d.OperationId
            JOIN ReplicaObservedRemoteV2 o ON o.ItemId = d.ItemId
            WHERE d.OperationId = $op AND d.ItemId = $item AND d.Status = 'conflict'
              AND h.ItemId = d.ItemId AND h.BaseRevision = d.BaseRevision AND h.Status = d.Status
              AND h.ResultRevision = d.ResultRevision AND h.ResultDeleted = d.ResultDeleted AND h.ResultTags = d.ResultTags
              AND d.ResultRevision <= o.Revision
              AND (d.ResultRevision < o.Revision OR d.ResultDeleted = o.Deleted)
            """, ("$op", Id(frozen.ConflictOperationId)), ("$item", Id(frozen.ItemId))))
            if (conflict.ExecuteScalar() is null) return false;
        using (var tags = Command(tx, """
            SELECT d.ResultTags, o.Tags FROM ReplicaDeletesV2 d JOIN ReplicaObservedRemoteV2 o ON o.ItemId = d.ItemId
            WHERE d.OperationId = $op AND d.ResultRevision = o.Revision AND d.ResultDeleted = 0
            """, ("$op", Id(frozen.ConflictOperationId))))
        using (var reader = tags.ExecuteReader())
            if (reader.Read() && (reader.IsDBNull(1) || !Equal(Decode(reader.GetString(0)), Decode(reader.GetString(1)))))
                return false;
        var item = Find(tx, frozen.ItemId);
        if (item is null || item.HasConflict || Pending(tx, frozen.ItemId) is not null ||
            Tombstone(tx, frozen.ItemId) is not null ||
            !item.DesiredTags.SequenceEqual(frozen.LocalTags, StringComparer.Ordinal))
            return false;
        using (var conflicts = Command(tx, "SELECT 1 FROM ReplicaConflicts WHERE ItemId = $item AND Resolved = 0 LIMIT 1", ("$item", Id(frozen.ItemId))))
            if (conflicts.ExecuteScalar() is not null) return false;
        using (var remote = Command(tx, """
            SELECT o.Revision, o.Deleted, o.Tags, m.MediaJson FROM ReplicaObservedRemoteV2 o
            LEFT JOIN ReplicaObservedMediaV2 m ON m.ItemId = o.ItemId AND m.Revision = o.Revision
            WHERE o.ItemId = $item
            """, ("$item", Id(frozen.ItemId))))
        using (var reader = remote.ExecuteReader())
        {
            if (!reader.Read() || reader.GetInt64(0) != frozen.RemoteRevision || reader.GetInt64(1) != 0 ||
                reader.IsDBNull(2) || reader.IsDBNull(3) ||
                !Decode(reader.GetString(2)).SequenceEqual(frozen.RemoteTags!, StringComparer.Ordinal) ||
                reader.GetString(3) != JsonSerializer.Serialize(frozen.RemoteMedia))
                return false;
        }
        ReplicaDeleteDecisionV2? previous = null;
        using (var other = Command(tx, """
            SELECT d.Payload FROM ReplicaDeleteDecisionsV2 d
            WHERE d.ConflictOperationId = $op AND NOT EXISTS
                (SELECT 1 FROM ReplicaDeleteDecisionSupersessionsV2 s WHERE s.PreviousDecisionId = d.DecisionId)
            """, ("$op", Id(frozen.ConflictOperationId))))
        using (var reader = other.ExecuteReader())
        {
            if (reader.Read())
            {
                previous = JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(reader.GetString(0))
                    ?? throw new InvalidDataException("Invalid staged deletion decision.");
                if (previous.ConflictOperationId != frozen.ConflictOperationId || previous.ItemId != frozen.ItemId ||
                    previous.LocalTags is null || previous.RemoteTags is null || previous.RemoteDeleted)
                    throw new InvalidDataException("Invalid staged deletion decision.");
                if (reader.Read()) throw new InvalidDataException("Multiple current deletion decisions.");
            }
        }
        if (previous is not null &&
            previous.LocalTags.SequenceEqual(frozen.LocalTags, StringComparer.Ordinal) &&
            previous.RemoteRevision == frozen.RemoteRevision && previous.RemoteDeleted == frozen.RemoteDeleted &&
            previous.RemoteTags is not null && previous.RemoteTags.SequenceEqual(frozen.RemoteTags!, StringComparer.Ordinal) &&
            previous.RemoteMedia == frozen.RemoteMedia)
        {
            // A durable stale receipt proves the prior attempt failed, even
            // when the state subsequently returns exactly to the old values.
            using var failed = Command(tx, """
                SELECT 1 FROM ReplicaDeleteDecisionApplicationsV2 WHERE DecisionId = $id
                AND (Status = 'stale' OR (Status = 'merge-conflict' AND $choice IN ('delete-latest', 'manual-keep')))
                """, ("$id", Id(previous.DecisionId)), ("$choice", frozen.Choice));
            if (failed.ExecuteScalar() is null) return false;
        }
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(frozen.DecisionId)));
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(frozen.ResolutionOperationId)));
        Execute(tx, """
            INSERT INTO ReplicaDeleteDecisionsV2 (DecisionId, ConflictOperationId, ResolutionOperationId, ItemId, Payload)
            VALUES ($id, $conflict, $resolution, $item, $payload)
            """, ("$id", Id(frozen.DecisionId)), ("$conflict", Id(frozen.ConflictOperationId)),
            ("$resolution", Id(frozen.ResolutionOperationId)), ("$item", Id(frozen.ItemId)), ("$payload", payload));
        if (previous is not null)
            Execute(tx, "INSERT INTO ReplicaDeleteDecisionSupersessionsV2 (PreviousDecisionId, NewDecisionId) VALUES ($old, $new)",
                ("$old", Id(previous.DecisionId)), ("$new", Id(frozen.DecisionId)));
        tx.Commit();
        return true;
    });

    public ReplicaDeleteDecisionV2[] DeleteDecisionsV2() => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT Payload FROM ReplicaDeleteDecisionsV2 ORDER BY DecisionId";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaDeleteDecisionV2>();
        while (reader.Read())
            result.Add(JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(reader.GetString(0))
                ?? throw new InvalidDataException("Invalid staged deletion decision."));
        return result.ToArray();
    });

    public ReplicaDeleteDecisionSupersessionV2[] DeleteDecisionSupersessionsV2() => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT PreviousDecisionId, NewDecisionId FROM ReplicaDeleteDecisionSupersessionsV2 ORDER BY PreviousDecisionId";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaDeleteDecisionSupersessionV2>();
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1))));
        return result.ToArray();
    });

    // This transaction is entirely local. Delete-latest queues an immutable
    // request; a caller must separately deliver it using the server's CAS.
    public ReplicaDeleteDecisionApplicationV2 ApplyDeleteDecisionV2(Guid decisionId) => Locked(() =>
    {
        if (decisionId == Guid.Empty) throw new ArgumentException("Invalid decision id.", nameof(decisionId));
        using var tx = _db.BeginTransaction();
        using (var prior = Command(tx, "SELECT Status, DeleteOperationId FROM ReplicaDeleteDecisionApplicationsV2 WHERE DecisionId = $id",
            ("$id", Id(decisionId))))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                var existing = new ReplicaDeleteDecisionApplicationV2(decisionId, reader.GetString(0),
                    reader.IsDBNull(1) ? null : Guid.Parse(reader.GetString(1)));
                reader.Close();
                tx.Commit();
                return existing;
            }
        }
        ReplicaDeleteDecisionV2 decision;
        using (var query = Command(tx, "SELECT Payload FROM ReplicaDeleteDecisionsV2 WHERE DecisionId = $id", ("$id", Id(decisionId))))
        {
            var payload = (string?)query.ExecuteScalar() ?? throw new InvalidOperationException("Staged decision not found.");
            decision = JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(payload)
                ?? throw new InvalidDataException("Invalid staged deletion decision.");
        }
        if (decision.DecisionId != decisionId || decision.ItemId == Guid.Empty || decision.ConflictOperationId == Guid.Empty ||
            decision.ResolutionOperationId == Guid.Empty || decision.Choice is not ("keep" or "delete-latest" or "manual-keep") ||
            decision.RemoteDeleted || decision.RemoteTags is null || decision.LocalTags is null || decision.RemoteRevision < 1 ||
            (decision.Choice == "manual-keep" ? decision.ChosenTags is null : decision.ChosenTags is not null))
            throw new InvalidDataException("Invalid staged deletion decision.");
        bool superseded;
        using (var query = Command(tx, "SELECT 1 FROM ReplicaDeleteDecisionSupersessionsV2 WHERE PreviousDecisionId = $id", ("$id", Id(decisionId))))
            superseded = query.ExecuteScalar() is not null;
        var status = superseded ? "superseded" : DecisionStillMatchesV2(tx, decision) ? decision.Choice : "stale";
        string? mergedTags = null;
        if (status == "manual-keep")
        {
            mergedTags = Encode(decision.ChosenTags!);
            if (!Decode(mergedTags).SequenceEqual(decision.ChosenTags!, StringComparer.Ordinal))
                throw new InvalidDataException("Invalid manual choice.");
        }
        if (status == "keep")
        {
            var baseline = Find(tx, decision.ItemId) ?? throw new InvalidDataException("Decision item missing.");
            string[] commonBase;
            using (var query = Command(tx, "SELECT BaseTags FROM ReplicaDeleteLocalBaseV2 WHERE ItemId = $item",
                ("$item", Id(decision.ItemId))))
            {
                var stored = (string?)query.ExecuteScalar();
                if (stored is null)
                {
                    // Old versions advanced ServerTags without retaining local
                    // ancestry. Never guess a base for such queued deletions.
                    using var legacy = Command(tx, """
                        SELECT 1 FROM ReplicaDeleteDecisionsV2 d JOIN ReplicaDeleteDecisionApplicationsV2 a
                            ON a.DecisionId = d.DecisionId
                        WHERE d.ResolutionOperationId = $op AND a.Status = 'delete-latest'
                        """, ("$op", Id(decision.ConflictOperationId)));
                    if (legacy.ExecuteScalar() is not null) status = "merge-conflict";
                }
                commonBase = stored is null ? baseline.ServerTags : Decode(stored);
            }
            // Removing the same base tag on both sides while adding alternatives
            // can represent competing renames; retain all versions instead.
            if (status == "merge-conflict" || PotentialRenameConflict(commonBase, decision.LocalTags, decision.RemoteTags))
                status = "merge-conflict";
            else
            {
                var merged = ThreeWayMerge.Tags(commonBase, decision.LocalTags, decision.RemoteTags);
                if (merged.Length > 100)
                    status = "merge-conflict";
                else
                    mergedTags = Encode(merged);
            }
        }
        Guid? deleteId = null;
        if (status is "keep" or "manual-keep" or "delete-latest")
        {
            if (status == "manual-keep")
            {
                var previous = Find(tx, decision.ItemId) ?? throw new InvalidDataException("Decision item missing.");
                Execute(tx, """
                    INSERT INTO ReplicaManualKeepAuditV2 (DecisionId, PreviousRevision, PreviousServerTags)
                    VALUES ($id, $revision, $tags)
                    """, ("$id", Id(decisionId)), ("$revision", previous.ServerRevision),
                    ("$tags", JsonSerializer.Serialize(previous.ServerTags)));
            }
            if (status == "delete-latest")
            {
                var baseline = Find(tx, decision.ItemId) ?? throw new InvalidDataException("Decision item missing.");
                // This remains the ancestry of DesiredTags through repeated
                // delete conflicts even as the server base advances.
                // Missing ancestry of an older queued delete stays unknown:
                // never replace it with an already advanced server base.
                using var legacy = Command(tx, """
                    SELECT 1 FROM ReplicaDeleteDecisionsV2 d JOIN ReplicaDeleteDecisionApplicationsV2 a
                        ON a.DecisionId = d.DecisionId
                    WHERE d.ResolutionOperationId = $op AND a.Status = 'delete-latest'
                    """, ("$op", Id(decision.ConflictOperationId)));
                if (legacy.ExecuteScalar() is null)
                    Execute(tx, "INSERT OR IGNORE INTO ReplicaDeleteLocalBaseV2 (ItemId, BaseTags) VALUES ($item, $tags)",
                        ("$item", Id(decision.ItemId)), ("$tags", JsonSerializer.Serialize(baseline.ServerTags)));
            }
            // Keep merges desired tags; delete-latest retains them unchanged.
            // Media, conflict history and all operation receipts are retained.
            if (Execute(tx, """
                UPDATE ReplicaItems SET Revision = $revision, ServerTags = $tags,
                    DesiredTags = CASE WHEN $merged IS NULL THEN DesiredTags ELSE $merged END WHERE Id = $item
                """, ("$revision", decision.RemoteRevision), ("$tags", JsonSerializer.Serialize(decision.RemoteTags)),
                ("$merged", (object?)mergedTags ?? DBNull.Value), ("$item", Id(decision.ItemId))) != 1)
                throw new InvalidDataException("Decision item missing.");
            if (Execute(tx, "DELETE FROM ReplicaDeletesV2 WHERE OperationId = $op AND ItemId = $item AND Status = 'conflict'",
                ("$op", Id(decision.ConflictOperationId)), ("$item", Id(decision.ItemId))) != 1)
                throw new InvalidDataException("Decision conflict changed.");
            if (status == "delete-latest")
            {
                deleteId = decision.ResolutionOperationId;
                Execute(tx, "INSERT INTO ReplicaDeletesV2 (OperationId, ItemId, BaseRevision) VALUES ($op, $item, $base)",
                    ("$op", Id(deleteId.Value)), ("$item", Id(decision.ItemId)), ("$base", decision.RemoteRevision));
            }
            else
                Execute(tx, "DELETE FROM ReplicaDeleteLocalBaseV2 WHERE ItemId = $item", ("$item", Id(decision.ItemId)));
        }
        Execute(tx, "INSERT INTO ReplicaDeleteDecisionApplicationsV2 (DecisionId, Status, DeleteOperationId) VALUES ($id, $status, $op)",
            ("$id", Id(decisionId)), ("$status", status), ("$op", deleteId is null ? DBNull.Value : Id(deleteId.Value)));
        tx.Commit();
        return new(decisionId, status, deleteId);
    });

    private bool DecisionStillMatchesV2(SqliteTransaction tx, ReplicaDeleteDecisionV2 decision)
    {
        var item = Find(tx, decision.ItemId);
        if (item is null || item.HasConflict || Pending(tx, decision.ItemId) is not null ||
            Tombstone(tx, decision.ItemId) is not null ||
            !item.DesiredTags.SequenceEqual(decision.LocalTags, StringComparer.Ordinal))
            return false;
        using (var conflicts = Command(tx, "SELECT 1 FROM ReplicaConflicts WHERE ItemId = $item AND Resolved = 0 LIMIT 1",
            ("$item", Id(decision.ItemId))))
            if (conflicts.ExecuteScalar() is not null) return false;
        using (var query = Command(tx, """
            SELECT d.ResultRevision, d.ResultDeleted, d.ResultTags, o.Revision, o.Deleted, o.Tags, m.MediaJson, d.BaseRevision
            FROM ReplicaDeletesV2 d JOIN ReplicaDeleteHistoryV2 h ON h.OperationId = d.OperationId
            JOIN ReplicaObservedRemoteV2 o ON o.ItemId = d.ItemId
            LEFT JOIN ReplicaObservedMediaV2 m ON m.ItemId = o.ItemId AND m.Revision = o.Revision
            WHERE d.OperationId = $op AND d.ItemId = $item AND d.Status = 'conflict'
              AND h.ItemId = d.ItemId AND h.BaseRevision = d.BaseRevision AND h.Status = d.Status
              AND h.ResultRevision = d.ResultRevision AND h.ResultDeleted = d.ResultDeleted AND h.ResultTags = d.ResultTags
            """, ("$op", Id(decision.ConflictOperationId)), ("$item", Id(decision.ItemId))))
        using (var reader = query.ExecuteReader())
        {
            if (!reader.Read() || reader.GetInt64(3) != decision.RemoteRevision || reader.GetInt64(4) != 0 ||
                reader.IsDBNull(5) || reader.IsDBNull(6) || item.ServerRevision != reader.GetInt64(7) || reader.GetInt64(0) > reader.GetInt64(3) ||
                !Decode(reader.GetString(5)).SequenceEqual(decision.RemoteTags!, StringComparer.Ordinal) ||
                reader.GetString(6) != JsonSerializer.Serialize(decision.RemoteMedia))
                return false;
            if (reader.GetInt64(0) == reader.GetInt64(3) &&
                (reader.GetInt64(1) != 0 || !Equal(Decode(reader.GetString(2)), Decode(reader.GetString(5)))))
                return false;
        }
        return true;
    }

    public ReplicaManualKeepAuditV2? ManualKeepAuditV2(Guid decisionId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        using var query = Command(tx, "SELECT PreviousRevision, PreviousServerTags FROM ReplicaManualKeepAuditV2 WHERE DecisionId = $id",
            ("$id", Id(decisionId)));
        using var reader = query.ExecuteReader();
        var result = reader.Read() ? new ReplicaManualKeepAuditV2(decisionId, reader.GetInt64(0), Decode(reader.GetString(1))) : null;
        reader.Close();
        tx.Commit();
        return result;
    });

    // Recording an intent does not resolve a conflict, authorize a later action, or
    // establish a CAS: a future resolver must revalidate all local and remote state.
    public void RecordDeleteDecisionIntentV2(Guid decisionId, Guid operationId, long expectedRevision, string choice) => Locked(() =>
    {
        if (decisionId == Guid.Empty || operationId == Guid.Empty || expectedRevision < 1 ||
            choice is not ("keep" or "delete-latest"))
            throw new ArgumentException("Invalid decision intent.");
        using var tx = _db.BeginTransaction();
        using (var prior = Command(tx, "SELECT OperationId, ExpectedRevision, Choice FROM ReplicaDeleteDecisionIntentsV2 WHERE DecisionId = $id", ("$id", Id(decisionId))))
        using (var reader = prior.ExecuteReader())
        {
            if (reader.Read())
            {
                if (reader.GetString(0) != Id(operationId) || reader.GetInt64(1) != expectedRevision || reader.GetString(2) != choice)
                    throw new InvalidOperationException("Decision id was already used with different content.");
                reader.Close();
                tx.Commit();
                return;
            }
        }
        using (var outcome = Command(tx, "SELECT 1 FROM ReplicaDeleteHistoryV2 WHERE OperationId = $op AND Status = 'conflict' AND ResultRevision = $revision",
            ("$op", Id(operationId)), ("$revision", expectedRevision)))
            if (outcome.ExecuteScalar() is null) throw new InvalidOperationException("Matching deletion conflict not found.");
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(decisionId)));
        Execute(tx, "INSERT INTO ReplicaDeleteDecisionIntentsV2 (DecisionId, OperationId, ExpectedRevision, Choice) VALUES ($id, $op, $revision, $choice)",
            ("$id", Id(decisionId)), ("$op", Id(operationId)), ("$revision", expectedRevision), ("$choice", choice));
        tx.Commit();
    });

    public ReplicaDeleteDecisionIntentV2[] DeleteDecisionIntentsV2() => Locked(() =>
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT DecisionId, OperationId, ExpectedRevision, Choice FROM ReplicaDeleteDecisionIntentsV2 ORDER BY DecisionId";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaDeleteDecisionIntentV2>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2), reader.GetString(3)));
        return result.ToArray();
    });

    // The lease spans network calls; cooperating processes use the same path-based file lock.
    public async Task<IDisposable> AcquireLegacySync(CancellationToken cancellationToken = default)
    {
        await _syncGate.WaitAsync(cancellationToken);
        try
        {
            var file = new FileStream(_protocolLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                Locked(RequireLegacy);
                return new SyncLease(_syncGate, file);
            }
            catch { file.Dispose(); throw; }
        }
        catch { _syncGate.Release(); throw; }
    }

    // Hold this lease throughout the scan and installation; no mode is persisted until commit.
    public async Task<V2Transition> AcquireV2Transition(CancellationToken cancellationToken = default, bool allowUnsyncedWork = false)
    {
        await _syncGate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = new FileStream(_protocolLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new V2Transition(this, new SyncLease(_syncGate, file), allowUnsyncedWork);
        }
        catch { _syncGate.Release(); throw; }
    }

    public sealed class V2Transition : IDisposable
    {
        private readonly ReplicaStore _store;
        private readonly bool _allowUnsyncedWork;
        private IDisposable? _lease;
        private readonly object _stateGate = new();
        private bool _installing;
        internal V2Transition(ReplicaStore store, IDisposable lease, bool allowUnsyncedWork)
        {
            _store = store;
            _lease = lease;
            _allowUnsyncedWork = allowUnsyncedWork;
        }
        public async Task InstallSnapshotAsync(ReplicaSnapshotEntryV2[] entries, MediaStore? mediaStore = null,
            long maxMediaBytes = 0, CancellationToken cancellationToken = default)
        {
            lock (_stateGate)
            {
                ObjectDisposedException.ThrowIf(_lease is null, this);
                if (_installing) throw new InvalidOperationException("Installation is already in progress.");
                _installing = true;
            }
            try { await _store.InstallSnapshotV2CoreAsync(entries, mediaStore, maxMediaBytes, _allowUnsyncedWork, cancellationToken); }
            finally { lock (_stateGate) _installing = false; }
        }
        public void Dispose()
        {
            lock (_stateGate)
            {
                if (_installing) throw new InvalidOperationException("Installation is in progress.");
                _lease?.Dispose();
                _lease = null;
            }
        }
    }

    private void RequireLegacy()
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT 1 FROM ReplicaProtocolV2 WHERE Id = 1";
        if (command.ExecuteScalar() is not null)
            throw new InvalidOperationException("V1 sync is disabled for a V2 replica.");
    }

    private sealed class SyncLease(SemaphoreSlim gate, FileStream file) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;
        public void Dispose()
        {
            var current = Interlocked.Exchange(ref _gate, null);
            if (current is null) return;
            file.Dispose();
            current.Release();
        }
    }

    // Tombstones retain local metadata, pending operations, conflicts and cached bytes.
    // A caller can inspect the existing item and pending operation to reconcile manually.
    public long? TombstoneRevisionV2(Guid itemId) => Locked(() =>
    {
        using var tx = _db.BeginTransaction();
        var revision = Tombstone(tx, itemId);
        tx.Commit();
        return revision;
    });

    // Installs an entire validated, version-consistent scan in one transaction. Absence means nothing.
    // Dirty live entries remain untouched; tombstones coexist with all local work.
    public async Task InstallSnapshotV2Async(ReplicaSnapshotEntryV2[] entries, MediaStore? mediaStore = null,
        long maxMediaBytes = 0, CancellationToken cancellationToken = default, bool allowUnsyncedWork = false)
    {
        using var transition = await AcquireV2Transition(cancellationToken, allowUnsyncedWork);
        await transition.InstallSnapshotAsync(entries, mediaStore, maxMediaBytes, cancellationToken);
    }

    private async Task InstallSnapshotV2CoreAsync(ReplicaSnapshotEntryV2[] entries, MediaStore? mediaStore,
        long maxMediaBytes, bool allowUnsyncedWork, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        cancellationToken.ThrowIfCancellationRequested();
        if (entries.Length > 10000)
            throw new InvalidDataException("V2 snapshot exceeds entry limit.");
        // Freeze mutable arrays before the first await so verified metadata cannot be swapped.
        entries = entries.Select(entry => entry is null ? null! : entry with { Tags = entry.Tags?.ToArray() }).ToArray();
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry?.Media is not { } media) continue;
            if (mediaStore is null || maxMediaBytes <= 0)
                throw new InvalidDataException("Verified bounded media is required.");
            using var stream = mediaStore.OpenRead(media.MediaId);
            if (stream.Length == 0 || stream.Length > maxMediaBytes)
                throw new InvalidDataException("Media exceeds the configured limit or is empty.");
            await mediaStore.Verify(media.MediaId, cancellationToken);
        }
        Locked(() =>
        {
        using var tx = _db.BeginTransaction();
        // A V1 operation may already have reached the server. Its ID cannot
        // safely be replayed as V2 because the server fingerprints protocols
        // differently. Do not strand it by switching off the V1 completion path.
        using (var legacyPending = Command(tx, """
            SELECT 1 FROM ReplicaPending p
            WHERE NOT EXISTS (SELECT 1 FROM ReplicaTagWritesV2 v WHERE v.OperationId = p.OperationId)
            LIMIT 1
            """))
            if (legacyPending.ExecuteScalar() is not null)
                throw new InvalidOperationException("Reconcile pending V1 tag operations before V2 activation or scan.");
        var seen = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is null || entry.ItemId == Guid.Empty || entry.Revision < 1 || !seen.Add(entry.ItemId)
                || (entry.Deleted && (entry.Tags is not null || entry.Media is not null))
                || (!entry.Deleted && entry.Tags is null))
                throw new InvalidDataException("Invalid V2 snapshot entry.");
            // A receipt is not installed as item state, but it is still durable
            // evidence. A later scan must not contradict or predate it.
            using (var receipts = Command(tx, """
                SELECT Status, Revision, RemoteTags, ValueTags FROM ReplicaTagWriteReceiptsV2 WHERE ItemId = $id
                """, ("$id", Id(entry.ItemId))))
            using (var receiptReader = receipts.ExecuteReader())
                while (receiptReader.Read())
                {
                    var status = receiptReader.GetString(0);
                    var receiptRevision = receiptReader.GetInt64(1);
                    if (entry.Revision < receiptRevision ||
                        (status == "deleted" && (!entry.Deleted || entry.Revision != receiptRevision)) ||
                        (entry.Revision == receiptRevision &&
                            (entry.Deleted != (status == "deleted") ||
                             (!entry.Deleted && !Equal(Decode(receiptReader.GetString(status == "applied" ? 3 : 2)), entry.Tags!)))))
                        throw new InvalidDataException("Snapshot contradicts a durable tag receipt.");
                }
            var item = Find(tx, entry.ItemId);
            // Dirty entries are intentionally not installed below. Nevertheless,
            // record what the scan saw, including before any write is prepared.
            // Otherwise a newer remote revision disappears without a trace.
            var dirty = item is not null && (item.ServerRevision == 0 || item.HasConflict
                || !Equal(item.ServerTags, item.DesiredTags) || Pending(tx, entry.ItemId) is not null);
            if (HasDelete(tx, entry.ItemId) || HasObservedRemoteV2(tx, entry.ItemId) || dirty)
            {
                if (dirty && !HasObservedRemoteV2(tx, entry.ItemId) && item!.ServerRevision > 0)
                    ObserveRemoteV2(tx, entry.ItemId, item.ServerRevision, false, Encode(item.ServerTags), allowOlder: false);
                ObserveRemoteV2(tx, entry.ItemId, entry.Revision, entry.Deleted,
                    entry.Deleted ? null : Encode(entry.Tags!), allowOlder: false);
                if (!entry.Deleted)
                    ObserveMediaV2(tx, entry.ItemId, entry.Revision, entry.Media);
            }
            var oldTombstone = Tombstone(tx, entry.ItemId);
            if (entry.Deleted)
            {
                using var conflictQuery = Command(tx, "SELECT MAX(RemoteRevision) FROM ReplicaConflicts WHERE ItemId = $id",
                    ("$id", Id(entry.ItemId)));
                var conflictRevision = conflictQuery.ExecuteScalar() as long?;
                if ((oldTombstone is not null && entry.Revision < oldTombstone)
                    || (item is not null && entry.Revision <= item.ServerRevision && oldTombstone is null)
                    || (conflictRevision is not null && entry.Revision <= conflictRevision))
                    throw new InvalidDataException("Stale or inconsistent tombstone.");
                Execute(tx, """
                    INSERT INTO ReplicaTombstonesV2 (ItemId, Revision) VALUES ($id, $revision)
                    ON CONFLICT(ItemId) DO UPDATE SET Revision = $revision
                    """, ("$id", Id(entry.ItemId)), ("$revision", entry.Revision));
                continue;
            }
            if (oldTombstone is not null)
                throw new InvalidDataException("A tombstoned item cannot be resurrected.");
            var tags = Decode(Encode(entry.Tags!));
            if (item is not null && entry.Revision < item.ServerRevision)
                throw new InvalidDataException("Stale live entry.");
            if (item is not null && entry.Revision == item.ServerRevision && !Equal(item.ServerTags, tags))
                throw new InvalidDataException("Server revision changed content.");
            var oldMedia = ReadMediaCore(entry.ItemId);
            if (oldMedia is not null && entry.Media is null)
                throw new InvalidDataException("A live entry cannot omit previously known media.");
            if (item is not null && entry.Revision == item.ServerRevision && oldMedia != entry.Media)
                throw new InvalidDataException("Server revision changed media.");
            if (item is null || (item.ServerRevision != 0 && !item.HasConflict
                && Equal(item.ServerTags, item.DesiredTags) && Pending(tx, entry.ItemId) is null && !HasDelete(tx, entry.ItemId)))
                InstallCore(tx, entry.ItemId, entry.Revision, tags);
            if (entry.Media is { } media)
            {
                if (media.ItemId != entry.ItemId || media.ContentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm")
                    || string.IsNullOrWhiteSpace(media.MediaId) || string.IsNullOrWhiteSpace(media.Name) || media.Name.Length > 200)
                    throw new InvalidDataException("Invalid media metadata.");
                var existing = ReadMediaCore(entry.ItemId);
                if (existing is not null && existing != media)
                    throw new InvalidDataException("Replacing cached media is not supported.");
                Execute(tx, "INSERT OR IGNORE INTO ReplicaMedia (ItemId, MediaId, ContentType, Name) VALUES ($item, $media, $type, $name)",
                    ("$item", Id(entry.ItemId)), ("$media", media.MediaId), ("$type", media.ContentType), ("$name", media.Name));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!allowUnsyncedWork && HasUnsyncedWork(tx))
            throw new InvalidOperationException("V2 activation would strand unsynced local work.");
        Execute(tx, "INSERT OR IGNORE INTO ReplicaProtocolV2 (Id) VALUES (1)");
        cancellationToken.ThrowIfCancellationRequested();
        tx.Commit();
        });
    }

    private bool HasUnsyncedWork(SqliteTransaction tx)
    {
        using (var pending = Command(tx, """
            SELECT 1 WHERE EXISTS (SELECT 1 FROM ReplicaPending)
                OR EXISTS (SELECT 1 FROM ReplicaNewItems)
                OR EXISTS (SELECT 1 FROM ReplicaConflicts WHERE Resolved = 0)
                OR EXISTS (SELECT 1 FROM ReplicaDeletesV2)
            """))
            if (pending.ExecuteScalar() is not null) return true;
        using var items = Command(tx, "SELECT Revision, ServerTags, DesiredTags, Conflict FROM ReplicaItems");
        using var reader = items.ExecuteReader();
        while (reader.Read())
            if (reader.GetInt64(0) == 0 || reader.GetInt64(3) != 0
                || !Equal(Decode(reader.GetString(1)), Decode(reader.GetString(2))))
                return true;
        return false;
    }

    // Called only inside the same transaction as the observation's source.
    // A delayed response may be older; an installed scan must never regress.
    private void ObserveRemoteV2(SqliteTransaction tx, Guid itemId, long revision, bool deleted, string? tags, bool allowOlder)
    {
        if (revision < 1 || (deleted ? tags is not null : tags is null))
            throw new InvalidDataException("Invalid remote observation.");
        using (var command = Command(tx, "SELECT Revision, Deleted, Tags FROM ReplicaObservedRemoteV2 WHERE ItemId = $id", ("$id", Id(itemId))))
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read())
            {
                var previousRevision = reader.GetInt64(0);
                var previousDeleted = reader.GetInt64(1) != 0;
                var previousTags = reader.IsDBNull(2) ? null : reader.GetString(2);
                if ((previousDeleted && !deleted && revision >= previousRevision) ||
                    (deleted && !previousDeleted && revision < previousRevision))
                    throw new InvalidDataException("Remote observation would resurrect a tombstone.");
                if (revision < previousRevision)
                {
                    if (!allowOlder) throw new InvalidDataException("Stale remote observation.");
                    return;
                }
                if (revision == previousRevision)
                {
                    if (deleted != previousDeleted || (!deleted && !Equal(Decode(previousTags!), Decode(tags!))))
                        throw new InvalidDataException("Remote revision changed content.");
                    return;
                }
                if (previousDeleted)
                    throw new InvalidDataException("Tombstone revision changed.");
            }
        }
        Execute(tx, """
            INSERT INTO ReplicaObservedRemoteV2 (ItemId, Revision, Deleted, Tags) VALUES ($id, $revision, $deleted, $tags)
            ON CONFLICT(ItemId) DO UPDATE SET Revision = $revision, Deleted = $deleted, Tags = $tags
            """, ("$id", Id(itemId)), ("$revision", revision), ("$deleted", deleted ? 1 : 0), ("$tags", (object?)tags ?? DBNull.Value));
    }

    private bool HasObservedRemoteV2(SqliteTransaction tx, Guid itemId)
    {
        using var command = Command(tx, "SELECT 1 FROM ReplicaObservedRemoteV2 WHERE ItemId = $id", ("$id", Id(itemId)));
        return command.ExecuteScalar() is not null;
    }

    // No row means media is unknown (e.g. observed in a delete result); JSON
    // null means a scan explicitly observed that the item has no media.
    private void ObserveMediaV2(SqliteTransaction tx, Guid itemId, long revision, ReplicaMedia? media)
    {
        var json = JsonSerializer.Serialize(media);
        using (var query = Command(tx, "SELECT MediaJson FROM ReplicaObservedMediaV2 WHERE ItemId = $id AND Revision = $revision",
            ("$id", Id(itemId)), ("$revision", revision)))
        {
            var old = (string?)query.ExecuteScalar();
            if (old is not null)
            {
                if (old != json) throw new InvalidDataException("Remote revision changed media.");
                return;
            }
        }
        Execute(tx, "INSERT INTO ReplicaObservedMediaV2 (ItemId, Revision, MediaJson) VALUES ($id, $revision, $media)",
            ("$id", Id(itemId)), ("$revision", revision), ("$media", json));
    }

    // Caller must verify every media original first. Apply the scan atomically against current local edits.
    public void InstallSnapshot((Guid ItemId, long Revision, string[] Tags, ReplicaMedia Media)[] entries)
    {
        Locked(() =>
        {
            RequireLegacy();
            using var tx = _db.BeginTransaction();
            foreach (var (itemId, revision, tags, media) in entries)
            {
                if (media.ItemId != itemId || media.ContentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm")
                    || string.IsNullOrWhiteSpace(media.Name) || media.Name.Length > 200)
                    throw new ArgumentException("Invalid media metadata.");
                var item = Find(tx, itemId);
                if (item is null || item.ServerRevision != revision)
                    InstallCore(tx, itemId, revision, tags);
                else if (!Equal(item.ServerTags, Decode(Encode(tags))))
                    throw new InvalidDataException("Server revision changed content.");
                var existing = ReadMediaCore(itemId);
                if (existing is not null && (existing.MediaId != media.MediaId || existing.ContentType != media.ContentType || existing.Name != media.Name))
                    throw new InvalidOperationException("Replacing cached media is not supported.");
                Execute(tx, """
                    INSERT OR IGNORE INTO ReplicaMedia (ItemId, MediaId, ContentType, Name)
                    VALUES ($item, $media, $type, $name)
                    """, ("$item", Id(itemId)), ("$media", media.MediaId), ("$type", media.ContentType), ("$name", media.Name));
            }
            Execute(tx, "INSERT INTO ReplicaState (Id, InitialSnapshotComplete) VALUES (1, 1) ON CONFLICT(Id) DO UPDATE SET InitialSnapshotComplete = 1");
            tx.Commit();
        });
    }

    // Both metadata and retry identifiers are durable before any upload begins.
    public Task CreateLocal(Guid itemId, string[] tags, string mediaId, string contentType, string name, MediaStore media, CancellationToken cancellationToken = default) =>
        CreateLocalCore(itemId, tags, mediaId, contentType, name, media, null, null, cancellationToken);

    // The receipt is immutable and survives publication and subsequent tag edits.
    public Task CreateJournalLocal(Guid importId, string sourceKind, Guid itemId, string[] tags, string mediaId, string contentType, string name, MediaStore media, CancellationToken cancellationToken = default)
    {
        if (importId == Guid.Empty)
            throw new ArgumentException("An import ID is required.", nameof(importId));
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceKind);
        return CreateLocalCore(itemId, tags, mediaId, contentType, name, media, importId, sourceKind, cancellationToken);
    }

    private async Task CreateLocalCore(Guid itemId, string[] tags, string mediaId, string contentType, string name, MediaStore media, Guid? importId, string? sourceKind, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (itemId == Guid.Empty || contentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm")
            || string.IsNullOrWhiteSpace(name) || name.Length > 200)
            throw new ArgumentException("Invalid local item.");
        var json = Encode(tags);
        var receiptTags = JsonSerializer.Serialize(tags);
        await media.Verify(mediaId, cancellationToken);
        Locked(() =>
        {
            using var tx = _db.BeginTransaction();
            if (Tombstone(tx, itemId) is not null)
                throw new InvalidOperationException("Cannot create a tombstoned item.");
            if (importId is not null)
            {
                using var receipt = Command(tx, "SELECT MediaId, ContentType, Name, InitialTags, ImportId, SourceKind, ItemId FROM ReplicaImportReceipts WHERE ItemId = $item OR ImportId = $import",
                    ("$item", Id(itemId)), ("$import", Id(importId.Value)));
                using var reader = receipt.ExecuteReader();
                if (reader.Read())
                {
                    if (reader.GetString(0) != mediaId || reader.GetString(1) != contentType ||
                        reader.GetString(2) != name || reader.GetString(3) != receiptTags ||
                        reader.GetString(4) != Id(importId.Value) || reader.GetString(5) != sourceKind ||
                        reader.GetString(6) != Id(itemId) || reader.Read())
                        throw new InvalidDataException("Import receipt does not match the staged intent.");
                    reader.Close();
                    if (Find(tx, itemId) is null || ReadMediaCore(itemId) is not { } existing ||
                        existing.MediaId != mediaId || existing.ContentType != contentType || existing.Name != name)
                        throw new InvalidDataException("Imported item no longer matches its receipt.");
                    tx.Commit();
                    return;
                }
            }
            Execute(tx, "INSERT INTO ReplicaItems (Id, Revision, ServerTags, DesiredTags, Conflict) VALUES ($item, 0, '[]', $tags, 0)",
                ("$item", Id(itemId)), ("$tags", json));
            Execute(tx, "INSERT INTO ReplicaMedia (ItemId, MediaId, ContentType, Name) VALUES ($item, $media, $type, $name)",
                ("$item", Id(itemId)), ("$media", mediaId), ("$type", contentType), ("$name", name));
            Execute(tx, """
                INSERT INTO ReplicaNewItems (ItemId, UploadId, CreateOperationId, AttachOperationId, InitialTags)
                VALUES ($item, $upload, $create, $attach, $tags)
                """, ("$item", Id(itemId)), ("$upload", Id(Guid.NewGuid())), ("$create", Id(Guid.NewGuid())),
                ("$attach", Id(Guid.NewGuid())), ("$tags", json));
            if (importId is not null)
                Execute(tx, "INSERT INTO ReplicaImportReceipts (ItemId, ImportId, SourceKind, MediaId, ContentType, Name, InitialTags) VALUES ($item, $import, $source, $media, $type, $name, $tags)",
                    ("$item", Id(itemId)), ("$import", Id(importId.Value)), ("$source", sourceKind!),
                    ("$media", mediaId), ("$type", contentType), ("$name", name), ("$tags", receiptTags));
            tx.Commit();
        });
    }

    private ReplicaNewItem[] NewItemsCore()
    {
        using var command = _db.CreateCommand();
        command.CommandText = """
            SELECT n.ItemId, n.UploadId, n.CreateOperationId, n.AttachOperationId, n.InitialTags, m.MediaId, m.ContentType, m.Name
            FROM ReplicaNewItems n JOIN ReplicaMedia m ON m.ItemId = n.ItemId ORDER BY n.ItemId
            """;
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaNewItem>();
        while (reader.Read())
        {
            var item = Guid.Parse(reader.GetString(0));
            result.Add(new(item, Guid.Parse(reader.GetString(1)), Guid.Parse(reader.GetString(2)), Guid.Parse(reader.GetString(3)),
                Decode(reader.GetString(4)), new(item, reader.GetString(5), reader.GetString(6), reader.GetString(7))));
        }
        return result.ToArray();
    }

    private void MarkPublishedCore(Guid itemId, Guid createOperationId)
    {
        RequireLegacy();
        using var tx = _db.BeginTransaction();
        string tags;
        using (var query = Command(tx, "SELECT InitialTags FROM ReplicaNewItems WHERE ItemId = $item AND CreateOperationId = $operation",
            ("$item", Id(itemId)), ("$operation", Id(createOperationId))))
            tags = (string?)query.ExecuteScalar() ?? throw new InvalidOperationException("Unexpected publication acknowledgement.");
        if (Execute(tx, "UPDATE ReplicaItems SET Revision = 1, ServerTags = $tags WHERE Id = $item AND Revision = 0",
            ("$tags", tags), ("$item", Id(itemId))) != 1)
            throw new InvalidOperationException("Local item is not awaiting publication.");
        Execute(tx, "DELETE FROM ReplicaNewItems WHERE ItemId = $item", ("$item", Id(itemId)));
        tx.Commit();
    }

    // Record a media reference only after verifying the complete local original.
    public async Task InstallMedia(Guid itemId, string mediaId, string contentType, string name, MediaStore media, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(media);
        if (contentType is not ("image/png" or "image/jpeg" or "image/gif" or "video/mp4" or "video/webm")
            || string.IsNullOrWhiteSpace(name) || name.Length > 200)
            throw new ArgumentException("Invalid media metadata.");
        await media.Verify(mediaId, cancellationToken);
        Locked(() =>
        {
            var existing = ReadMediaCore(itemId);
            if (existing is not null && (existing.MediaId != mediaId || existing.ContentType != contentType || existing.Name != name))
                throw new InvalidOperationException("Replacing cached media is not supported.");
            using var tx = _db.BeginTransaction();
            Execute(tx, """
                INSERT OR IGNORE INTO ReplicaMedia (ItemId, MediaId, ContentType, Name)
                VALUES ($item, $media, $type, $name)
                """, ("$item", Id(itemId)), ("$media", mediaId), ("$type", contentType), ("$name", name));
            tx.Commit();
        });
    }

    private ReplicaItem[] ListCore()
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT Id, Revision, ServerTags, DesiredTags, Conflict FROM ReplicaItems ORDER BY Id";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaItem>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), reader.GetInt64(1), Decode(reader.GetString(2)),
                Decode(reader.GetString(3)), reader.GetInt64(4) != 0));
        return result.ToArray();
    }

    private ReplicaMedia? ReadMediaCore(Guid itemId)
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT MediaId, ContentType, Name FROM ReplicaMedia WHERE ItemId = $item";
        command.Parameters.AddWithValue("$item", Id(itemId));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(itemId, reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    private void InstallCore(Guid itemId, long revision, string[] tags)
    {
        using var tx = _db.BeginTransaction();
        InstallCore(tx, itemId, revision, tags);
        tx.Commit();
    }

    private void InstallCore(SqliteTransaction tx, Guid itemId, long revision, string[] tags)
    {
        if (itemId == Guid.Empty || revision < 1)
            throw new ArgumentException("Invalid snapshot.");
        var json = Encode(tags);
        if (Tombstone(tx, itemId) is not null)
            throw new InvalidOperationException("Cannot overwrite a tombstone.");
        var item = Find(tx, itemId);
        if (item is not null && (item.ServerRevision == 0 || item.HasConflict || !Equal(item.ServerTags, item.DesiredTags) || Pending(tx, itemId) is not null || HasDelete(tx, itemId)))
            throw new InvalidOperationException("Cannot overwrite local work.");
        if (item is not null && revision < item.ServerRevision)
            throw new InvalidOperationException("Cannot install an older snapshot.");
        if (item is not null && revision == item.ServerRevision && !Equal(item.ServerTags, Decode(json)))
            throw new InvalidOperationException("Snapshot disagrees with an existing revision.");
        Execute(tx, """
            INSERT INTO ReplicaItems (Id, Revision, ServerTags, DesiredTags, Conflict)
            VALUES ($id, $rev, $tags, $tags, 0)
            ON CONFLICT(Id) DO UPDATE SET Revision = $rev, ServerTags = $tags, DesiredTags = $tags
            """, ("$id", Id(itemId)), ("$rev", revision), ("$tags", json));
    }

    private ReplicaItem? ReadCore(Guid itemId)
    {
        using var tx = _db.BeginTransaction();
        var result = Find(tx, itemId);
        tx.Commit();
        return result;
    }

    private void EditCore(Guid itemId, string[] tags)
    {
        var json = Encode(tags);
        using var tx = _db.BeginTransaction();
        if (Execute(tx, "UPDATE ReplicaItems SET DesiredTags = $tags WHERE Id = $id",
            ("$tags", json), ("$id", Id(itemId))) != 1)
            throw new KeyNotFoundException("Replica item not found.");
        tx.Commit();
    }

    // Persist the immutable operation before attempting RPC; retry exactly this id and payload.
    private OfflineOperation? PrepareCore(Guid itemId)
    {
        using var tx = _db.BeginTransaction();
        if (Tombstone(tx, itemId) is not null)
            throw new InvalidOperationException("Cannot publish edits to a tombstoned item.");
        var item = Find(tx, itemId) ?? throw new KeyNotFoundException("Replica item not found.");
        if (item.ServerRevision == 0)
            throw new InvalidOperationException("Publish the new item before syncing tags.");
        if (item.HasConflict)
            throw new InvalidOperationException("Resolve the conflict before syncing.");
        var pending = Pending(tx, itemId);
        if (pending is not null)
        {
            tx.Commit();
            return pending;
        }
        if (Equal(item.ServerTags, item.DesiredTags))
        {
            tx.Commit();
            return null;
        }
        var operation = new OfflineOperation(Guid.NewGuid(), item.Id, item.ServerRevision, Encode(item.ServerTags), Encode(item.DesiredTags));
        Execute(tx, "INSERT INTO ReplicaOperationIds (Id) VALUES ($id)", ("$id", Id(operation.Id)));
        Execute(tx, """
            INSERT INTO ReplicaPending (OperationId, ItemId, BaseRevision, BaseTags, SubmittedTags)
            VALUES ($op, $item, $revision, $base, $submitted)
            """, ("$op", Id(operation.Id)), ("$item", Id(item.Id)), ("$revision", item.ServerRevision),
            ("$base", operation.BaseValue), ("$submitted", operation.LocalValue));
        tx.Commit();
        return operation;
    }

    private void AppliedCore(Guid itemId, Guid operationId, long revision, string[] serverTags)
    {
        var remote = Decode(Encode(serverTags));
        using var tx = _db.BeginTransaction();
        if (Tombstone(tx, itemId) is not null)
            throw new InvalidOperationException("Cannot apply an acknowledgement after a tombstone.");
        var item = Find(tx, itemId) ?? throw new KeyNotFoundException("Replica item not found.");
        var operation = Pending(tx, itemId);
        if (operation is null || operation.Id != operationId || revision < operation.BaseRevision)
            throw new InvalidOperationException("Unexpected acknowledgement.");
        if (revision == operation.BaseRevision && !Equal(Decode(operation.BaseValue), remote))
            throw new InvalidOperationException("Acknowledgement disagrees with the base revision.");
        var submitted = Decode(operation.LocalValue);
        if (PotentialRenameConflict(submitted, item.DesiredTags, remote))
            SaveConflict(tx, operation, revision, submitted, item.DesiredTags, remote);
        else
        {
            var desired = ThreeWayMerge.Tags(submitted, item.DesiredTags, remote);
            Execute(tx, "UPDATE ReplicaItems SET Revision = $revision, ServerTags = $remote, DesiredTags = $desired WHERE Id = $id",
                ("$revision", revision), ("$remote", Encode(remote)), ("$desired", Encode(desired)), ("$id", Id(itemId)));
        }
        Execute(tx, "DELETE FROM ReplicaPending WHERE OperationId = $op", ("$op", Id(operationId)));
        tx.Commit();
    }

    private void ConflictCore(Guid itemId, Guid operationId, long remoteRevision, string[] serverTags)
    {
        var remote = Decode(Encode(serverTags));
        using var tx = _db.BeginTransaction();
        if (Tombstone(tx, itemId) is not null)
            throw new InvalidOperationException("Cannot apply a tag conflict after a tombstone.");
        var item = Find(tx, itemId) ?? throw new KeyNotFoundException("Replica item not found.");
        var operation = Pending(tx, itemId);
        if (operation is null || operation.Id != operationId || remoteRevision <= operation.BaseRevision)
            throw new InvalidOperationException("Unexpected conflict.");
        SaveConflict(tx, operation, remoteRevision, Decode(operation.BaseValue), item.DesiredTags, remote);
        Execute(tx, "DELETE FROM ReplicaPending WHERE OperationId = $op", ("$op", Id(operationId)));
        tx.Commit();
    }

    // Resolution preserves the entire conflict record and will be sent as a fresh operation.
    private bool ResolveCore(Guid operationId, string[] chosenTags, string[]? expectedLocalTags)
    {
        var chosen = Encode(chosenTags);
        using var tx = _db.BeginTransaction();
        if (expectedLocalTags is null)
        {
            using var mode = Command(tx, "SELECT 1 FROM ReplicaProtocolV2 WHERE Id = 1");
            if (mode.ExecuteScalar() is not null)
                throw new InvalidOperationException("V2 conflict resolution requires expected local tags.");
        }
        string item;
        long revision;
        string remote;
        using (var query = Command(tx, "SELECT ItemId, RemoteRevision, RemoteTags FROM ReplicaConflicts WHERE OperationId = $op AND Resolved = 0",
            ("$op", Id(operationId))))
        using (var reader = query.ExecuteReader())
        {
            if (!reader.Read())
                throw new InvalidOperationException("Unresolved conflict not found.");
            item = reader.GetString(0);
            revision = reader.GetInt64(1);
            remote = reader.GetString(2);
        }
        if (Tombstone(tx, Guid.Parse(item)) is not null)
            throw new InvalidOperationException("Cannot resolve a tag conflict against a tombstone.");
        using (var observed = Command(tx, "SELECT Revision, Deleted, Tags FROM ReplicaObservedRemoteV2 WHERE ItemId = $item",
            ("$item", item)))
        using (var reader = observed.ExecuteReader())
            if (reader.Read() && (reader.GetInt64(1) != 0 || reader.GetInt64(0) > revision ||
                (reader.GetInt64(0) == revision && !Equal(Decode(reader.GetString(2)), Decode(remote)))))
                throw new InvalidOperationException("Tag conflict is stale against a newer observation.");
        if (expectedLocalTags is not null)
        {
            var current = Find(tx, Guid.Parse(item)) ?? throw new InvalidOperationException("Conflict item not found.");
            if (!current.DesiredTags.SequenceEqual(expectedLocalTags, StringComparer.Ordinal))
                return false;
        }
        Execute(tx, "UPDATE ReplicaItems SET Revision = $rev, ServerTags = $remote, DesiredTags = $chosen, Conflict = 0 WHERE Id = $item",
            ("$rev", revision), ("$remote", remote), ("$chosen", chosen), ("$item", item));
        Execute(tx, "UPDATE ReplicaConflicts SET Resolved = 1 WHERE OperationId = $op", ("$op", Id(operationId)));
        tx.Commit();
        return true;
    }

    private ReplicaConflict[] ConflictsCore()
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT OperationId, ItemId, RemoteRevision, BaseTags, SubmittedTags, LocalTags, RemoteTags, Resolved FROM ReplicaConflicts ORDER BY rowid";
        using var reader = command.ExecuteReader();
        var result = new List<ReplicaConflict>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetInt64(2),
                Decode(reader.GetString(3)), Decode(reader.GetString(4)), Decode(reader.GetString(5)), Decode(reader.GetString(6)), reader.GetInt64(7) != 0));
        return result.ToArray();
    }

    private void SaveConflict(SqliteTransaction tx, OfflineOperation operation, long remoteRevision, string[] baseline, string[] local, string[] remote)
    {
        Execute(tx, """
            INSERT INTO ReplicaConflicts (OperationId, ItemId, RemoteRevision, BaseTags, SubmittedTags, LocalTags, RemoteTags)
            VALUES ($op, $item, $revision, $base, $submitted, $local, $remote)
            """, ("$op", Id(operation.Id)), ("$item", Id(operation.ItemId)), ("$revision", remoteRevision),
            ("$base", Encode(baseline)), ("$submitted", operation.LocalValue), ("$local", Encode(local)), ("$remote", Encode(remote)));
        Execute(tx, "UPDATE ReplicaItems SET Conflict = 1 WHERE Id = $id", ("$id", Id(operation.ItemId)));
    }

    private ReplicaItem? Find(SqliteTransaction tx, Guid itemId)
    {
        using var query = Command(tx, "SELECT Revision, ServerTags, DesiredTags, Conflict FROM ReplicaItems WHERE Id = $id", ("$id", Id(itemId)));
        using var reader = query.ExecuteReader();
        return reader.Read() ? new(itemId, reader.GetInt64(0), Decode(reader.GetString(1)), Decode(reader.GetString(2)), reader.GetInt64(3) != 0) : null;
    }

    private OfflineOperation? Pending(SqliteTransaction tx, Guid itemId)
    {
        using var query = Command(tx, "SELECT OperationId, BaseRevision, BaseTags, SubmittedTags FROM ReplicaPending WHERE ItemId = $id", ("$id", Id(itemId)));
        using var reader = query.ExecuteReader();
        return reader.Read() ? new(Guid.Parse(reader.GetString(0)), itemId, reader.GetInt64(1), reader.GetString(2), reader.GetString(3)) : null;
    }

    private long? Tombstone(SqliteTransaction tx, Guid itemId)
    {
        using var query = Command(tx, "SELECT Revision FROM ReplicaTombstonesV2 WHERE ItemId = $id", ("$id", Id(itemId)));
        return (long?)query.ExecuteScalar();
    }

    private bool HasDelete(SqliteTransaction tx, Guid itemId)
    {
        using var query = Command(tx, "SELECT 1 FROM ReplicaDeletesV2 WHERE ItemId = $id", ("$id", Id(itemId)));
        return query.ExecuteScalar() is not null;
    }

    private static bool PotentialRenameConflict(string[] baseline, string[] local, string[] remote)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var removedBoth = baseline.Except(local, comparer).Intersect(baseline.Except(remote, comparer), comparer).Any();
        var localAdded = local.Except(baseline, comparer).ToHashSet(comparer);
        var remoteAdded = remote.Except(baseline, comparer).ToHashSet(comparer);
        return removedBoth && (localAdded.Count > 0 || remoteAdded.Count > 0) && !localAdded.SetEquals(remoteAdded);
    }

    private static bool Equal(string[] a, string[] b) => a.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b);
    private static string Encode(string[] tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Length > 100 || tags.Any(x => x is null || x.Length > 100))
            throw new ArgumentException("Invalid tags.", nameof(tags));
        return JsonSerializer.Serialize(ThreeWayMerge.Tags([], tags, []));
    }
    private static string[] Decode(string value) => JsonSerializer.Deserialize<string[]>(value) ?? throw new InvalidDataException("Invalid tags.");
    private static string Id(Guid id) => id.ToString("D");

    private int Execute(SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(tx, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        var command = _db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private void Locked(Action action)
    {
        lock (_gate)
            action();
    }

    private T Locked<T>(Func<T> action)
    {
        lock (_gate)
            return action();
    }

    public void Dispose() => Locked(_db.Dispose);
}
