using System.Reflection;
using System.Text.Json;
using MemeApp.Local.Contracts;
using MemeApp.Sync;
using MemeApp.Sync.Client;
using Microsoft.Data.Sqlite;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

var root = Path.Combine(Path.GetTempPath(), $"memeapp-sync-concurrency-{Guid.NewGuid():N}");
Directory.CreateDirectory(root);
try
{
    using var replica = new ReplicaStore(Path.Combine(root, "a.sqlite"), "owner");
    using var other = new ReplicaStore(Path.Combine(root, "b.sqlite"), "owner");
    var item = Guid.NewGuid();
    replica.Install(item, 1, ["base"]);
    replica.Edit(item, ["base", "edit"]);
    var api = DispatchProxy.Create<ILocalLibraryApi, FakeApi>();
    var fake = (FakeApi)api;
    var first = new ReplicaSynchronizer(api, replica, root, 1024);
    var second = new ReplicaSynchronizer(api, replica, root, 1024);
    var parallel = new ReplicaSynchronizer(api, other, root, 1024);

    var running = first.Synchronize("first");
    await fake.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
    var waiting = second.Synchronize("second");
    using var cancelled = new CancellationTokenSource();
    var cancelledWaiter = second.Synchronize("cancelled", cancelled.Token);
    cancelled.Cancel();
    try { await cancelledWaiter; throw new Exception("Waiting cancellation was ignored"); }
    catch (OperationCanceledException) { }
    Check(fake.Updates == 1 && !waiting.IsCompleted, "Same-store passes overlapped");
    Check(await parallel.Synchronize("other").WaitAsync(TimeSpan.FromSeconds(10)), "Different store was blocked");
    fake.Release.TrySetResult();
    Check(await running.WaitAsync(TimeSpan.FromSeconds(10)), "First pass failed");
    Check(await waiting.WaitAsync(TimeSpan.FromSeconds(10)), "Waiting pass failed");
    Check(fake.Updates == 1 && replica.Read(item)!.ServerRevision == 2, "Duplicate acknowledgement or incorrect state");

    // A failed pass must release the gate, and retry the persisted operation.
    replica.Edit(item, ["base", "edit", "again"]);
    fake.FailNext = true;
    try { await first.Synchronize("failure"); throw new Exception("Expected API failure"); }
    catch (InvalidDataException) { }
    Check(await second.Synchronize("retry").WaitAsync(TimeSpan.FromSeconds(10)), "Retry after failure failed");
    Check(fake.LastFailedOperation == fake.LastOperation, "Retry changed operation ID");
    // V2 mode must reject publication before any media upload or create RPC, even for
    // a locally new item whose ID has acquired a remote tombstone.
    using var staged = new ReplicaStore(Path.Combine(root, "staged.sqlite"), "owner");
    var originals = new MediaStore(root);
    var mediaId = await originals.Put(new MemoryStream([1, 2, 3]), 100);
    var newId = Guid.NewGuid();
    await staged.CreateLocal(newId, ["offline"], mediaId, "image/png", "x.png", originals);
    try { await staged.InstallSnapshotV2Async([new(newId, 1, true, null, null)]); throw new Exception("Unpublished item allowed activation"); }
    catch (InvalidOperationException) { }
    using (await staged.AcquireLegacySync()) { }
    Check(staged.TombstoneRevisionV2(newId) is null && staged.NewItems().Length == 1, "Rejected activation changed new item");
    await staged.InstallSnapshotV2Async([new(newId, 1, true, null, null)], allowUnsyncedWork: true);
    try { await new ReplicaPublish(api, staged, root, 100).PushNew("token"); throw new Exception("V1 publication accepted"); }
    catch (InvalidOperationException) { }
    Check(staged.NewItems().Length == 1, "Tombstoned new item lost pending publication");

    // Exercise the intentionally internal V2 pull entrypoint with malformed wire data.
    var v2Api = DispatchProxy.Create<ILocalLibraryApi, V2FakeApi>();
    var v2Fake = (V2FakeApi)v2Api;
    using var wireReplica = new ReplicaStore(Path.Combine(root, "wire.sqlite"), "owner");
    var type = typeof(ReplicaSynchronizer).Assembly.GetType("MemeApp.Sync.Client.ReplicaDownloadV2")!;
    var downloader = Activator.CreateInstance(type, v2Api, wireReplica, root, 100L)!;
    var pull = type.GetMethod("Pull", BindingFlags.Instance | BindingFlags.NonPublic)!;
    async Task Pull() => await (Task)pull.Invoke(downloader, ["token", CancellationToken.None])!;
    v2Fake.Json = """{"HasMore":false,"Next":"","Entries":[]}""";
    try { await Pull(); throw new Exception("Missing version accepted"); }
    catch (JsonException) { }
    v2Fake.Json = $$"""{"Version":1,"HasMore":false,"Next":"{{newId:D}}","Entries":[{"ItemId":"{{newId:D}}","Revision":1,"Tags":[],"Media":null}]}""";
    try { await Pull(); throw new Exception("Missing deleted flag accepted"); }
    catch (JsonException) { }
    using (await wireReplica.AcquireLegacySync()) { }
    // Unknown publish outcome retains the exact request across restarts and edits.
    var deletePath = Path.Combine(root, "delete.sqlite");
    var deleteItem = Guid.NewGuid();
    ReplicaDeleteV2 request;
    using (var deletes = new ReplicaStore(deletePath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(deleteItem, 3, false, ["base"], null)]);
        request = deletes.PrepareDeleteV2(deleteItem);
        deletes.Edit(deleteItem, ["base", "concurrent"]);
        Check(deletes.PrepareDeleteV2(deleteItem) == request, "Edit changed in-flight deletion");
    }
    using (var deletes = new ReplicaStore(deletePath, "owner"))
    {
        Check(deletes.PendingDeletesV2().Single() == request, "Delete intent lost on restart");
        var outcome = new ReplicaDeleteResultV2(request.OperationId, deleteItem, 3, "applied", 4, true, ["base"]);
        deletes.CompleteDeleteV2(outcome);
        deletes.CompleteDeleteV2(outcome);
        Check(deletes.Read(deleteItem)!.DesiredTags.Contains("concurrent"), "Concurrent edit lost");
        Check(deletes.TombstoneRevisionV2(deleteItem) == 4 && deletes.PendingDeletesV2().Length == 0, "Delete not recorded");
    }
    using (var deletes = new ReplicaStore(deletePath, "owner"))
        Check(deletes.DeleteResultsV2().Single().OperationId == request.OperationId, "Delete outcome lost on restart");

    var conflictPath = Path.Combine(root, "delete-conflict.sqlite");
    using (var deletes = new ReplicaStore(conflictPath, "owner"))
    {
        var id = Guid.NewGuid();
        await deletes.InstallSnapshotV2Async([new(id, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(id);
        deletes.Edit(id, ["local"]);
        deletes.CompleteDeleteV2(new(op.OperationId, id, 1, "conflict", 2, false, ["remote"]));
        Check(deletes.Read(id)!.DesiredTags.Contains("local") && deletes.DeleteResultsV2().Single().Tags.Contains("remote"),
            "Deletion conflict lost work");
    }
    // Simulate an old database and a future reconciler retiring an active slot.
    // This test-only SQL does not implement a resolution or send a delete.
    var historyPath = Path.Combine(root, "delete-history.sqlite");
    var historyItem = Guid.NewGuid();
    ReplicaDeleteResultV2 firstOutcome;
    var decisionId = Guid.NewGuid();
    using (var deletes = new ReplicaStore(historyPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(historyItem, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(historyItem);
        firstOutcome = new(op.OperationId, historyItem, 1, "conflict", 2, false, ["remote"]);
        deletes.CompleteDeleteV2(firstOutcome);
    }
    using (var db = new SqliteConnection($"Data Source={historyPath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DROP TABLE ReplicaDeleteDecisionIntentsV2; DROP TABLE ReplicaDeleteHistoryV2;";
        cmd.ExecuteNonQuery();
    }
    using (var deletes = new ReplicaStore(historyPath, "owner"))
    {
        Check(deletes.DeleteResultsV2().Single().OperationId == firstOutcome.OperationId, "Old outcome was not migrated");
        deletes.CompleteDeleteV2(firstOutcome);
        deletes.RecordDeleteDecisionIntentV2(decisionId, firstOutcome.OperationId, 2, "keep");
        deletes.RecordDeleteDecisionIntentV2(decisionId, firstOutcome.OperationId, 2, "keep");
        try { deletes.RecordDeleteDecisionIntentV2(decisionId, firstOutcome.OperationId, 2, "delete-latest"); throw new Exception("Decision mismatch accepted"); }
        catch (InvalidOperationException) { }
        Check(deletes.Read(historyItem)!.ServerRevision == 1 && deletes.PendingDeletesV2().Length == 0,
            "Recording decision performed a resolution");
    }
    using (var db = new SqliteConnection($"Data Source={historyPath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            DELETE FROM ReplicaDeletesV2;
            UPDATE ReplicaItems SET Revision = 2, ServerTags = '["remote"]', DesiredTags = '["remote"]';
            """;
        cmd.ExecuteNonQuery();
    }
    ReplicaDeleteResultV2 secondOutcome;
    using (var deletes = new ReplicaStore(historyPath, "owner"))
    {
        deletes.RecordDeleteDecisionIntentV2(decisionId, firstOutcome.OperationId, 2, "keep");
        var op = deletes.PrepareDeleteV2(historyItem);
        secondOutcome = new(op.OperationId, historyItem, 2, "conflict", 3, false, ["newer"]);
        deletes.CompleteDeleteV2(secondOutcome);
        deletes.CompleteDeleteV2(firstOutcome);
        try { deletes.CompleteDeleteV2(firstOutcome with { Revision = 4 }); throw new Exception("Historical mismatch accepted"); }
        catch (InvalidOperationException) { }
        Check(deletes.DeleteResultsV2().Length == 2, "Sequential history missing");
    }
    using (var deletes = new ReplicaStore(historyPath, "owner"))
    {
        deletes.CompleteDeleteV2(firstOutcome);
        deletes.CompleteDeleteV2(secondOutcome);
        deletes.RecordDeleteDecisionIntentV2(decisionId, firstOutcome.OperationId, 2, "keep");
        Check(deletes.DeleteResultsV2().Length == 2, "History lost after restart");
        Check(deletes.DeleteDecisionIntentsV2().Single() == new ReplicaDeleteDecisionIntentV2(decisionId, firstOutcome.OperationId, 2, "keep"),
            "Decision intent lost after restart");
    }
    // Simulate upgrade of a database with historical outcomes but no active row
    // and no observation tables from the newer version.
    using (var db = new SqliteConnection($"Data Source={historyPath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM ReplicaDeletesV2; DROP TABLE ReplicaObservedMediaV2; DROP TABLE ReplicaObservedRemoteV2;";
        cmd.ExecuteNonQuery();
    }
    using (var deletes = new ReplicaStore(historyPath, "owner"))
    {
        Check(deletes.ObservedRemoteV2(historyItem) is { Revision: 3, Deleted: false }, "History-only upgrade lost newer evidence");
        deletes.Edit(historyItem, ["unsynced"]);
        await deletes.InstallSnapshotV2Async([new(historyItem, 4, false, ["latest"], null)], allowUnsyncedWork: true);
        try { await deletes.InstallSnapshotV2Async([new(historyItem, 3, false, ["newer"], null)], allowUnsyncedWork: true); throw new Exception("History-only stale scan accepted"); }
        catch (InvalidDataException) { }
        Check(deletes.ObservedRemoteV2(historyItem)!.Revision == 4 && deletes.Read(historyItem)!.DesiredTags.SequenceEqual(["unsynced"]),
            "History-only observation or local edit lost");
    }
    using (var deletes = new ReplicaStore(historyPath, "owner"))
        Check(deletes.ObservedRemoteV2(historyItem) is { Revision: 4, Deleted: false }, "History-only observation lost on restart");
    // An old process can complete an active row after the new instance opened
    // and migrated. Matching retries must repair history without reopening it.
    var oldWriterPath = Path.Combine(root, "delete-old-writer.sqlite");
    var oldWriterItem = Guid.NewGuid();
    ReplicaDeleteResultV2 oldWriterOutcome;
    using (var deletes = new ReplicaStore(oldWriterPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(oldWriterItem, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(oldWriterItem);
        oldWriterOutcome = new(op.OperationId, oldWriterItem, 1, "conflict", 2, false, ["remote"]);
        using (var db = new SqliteConnection($"Data Source={oldWriterPath};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                UPDATE ReplicaDeletesV2 SET Status = 'conflict', ResultRevision = 2,
                    ResultDeleted = 0, ResultTags = '["remote"]' WHERE OperationId = $op
                """;
            cmd.Parameters.AddWithValue("$op", op.OperationId.ToString("D"));
            cmd.ExecuteNonQuery();
        }
        try { deletes.CompleteDeleteV2(oldWriterOutcome with { Tags = ["wrong"] }); throw new Exception("Old writer mismatch accepted"); }
        catch (InvalidOperationException) { }
        Check(deletes.DeleteResultsV2().Length == 0, "Mismatch wrote history");
        deletes.CompleteDeleteV2(oldWriterOutcome);
        Check(deletes.DeleteResultsV2().Single().OperationId == op.OperationId, "Old writer outcome not repaired");
        deletes.CompleteDeleteV2(oldWriterOutcome);
    }
    using (var deletes = new ReplicaStore(oldWriterPath, "owner"))
    {
        deletes.CompleteDeleteV2(oldWriterOutcome);
        Check(deletes.DeleteResultsV2().Single().Tags.SequenceEqual(["remote"]), "Repaired history lost after restart");
    }
    var observedPath = Path.Combine(root, "delete-observed.sqlite");
    var observedItem = Guid.NewGuid();
    var anotherItem = Guid.NewGuid();
    using (var deletes = new ReplicaStore(observedPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(observedItem, 1, false, ["base"], null), new(anotherItem, 1, false, ["other"], null)]);
        var op = deletes.PrepareDeleteV2(observedItem);
        deletes.Edit(observedItem, ["local"]);
        deletes.CompleteDeleteV2(new(op.OperationId, observedItem, 1, "conflict", 2, false, ["remote"]));
        Check(deletes.ObservedRemoteV2(observedItem)!.Revision == 2, "Conflict observation missing");
        await deletes.InstallSnapshotV2Async([new(observedItem, 3, false, ["newer"], null)], allowUnsyncedWork: true);
        Check(deletes.ObservedRemoteV2(observedItem)!.Tags!.SequenceEqual(["newer"]) &&
            deletes.Read(observedItem)!.DesiredTags.SequenceEqual(["local"]), "Snapshot lost remote or local work");
        try { await deletes.InstallSnapshotV2Async([new(observedItem, 2, false, ["remote"], null)], allowUnsyncedWork: true); throw new Exception("Stale scan accepted"); }
        catch (InvalidDataException) { }
        try { await deletes.InstallSnapshotV2Async([new(observedItem, 3, false, ["wrong"], null)], allowUnsyncedWork: true); throw new Exception("Changed revision accepted"); }
        catch (InvalidDataException) { }
        try
        {
            await deletes.InstallSnapshotV2Async([new(observedItem, 4, false, ["later"], null),
                new(anotherItem, 2, true, ["invalid"], null)], allowUnsyncedWork: true);
            throw new Exception("Malformed scan accepted");
        }
        catch (InvalidDataException) { }
        Check(deletes.ObservedRemoteV2(observedItem)!.Revision == 3, "Malformed scan partially committed");
        await deletes.InstallSnapshotV2Async([new(observedItem, 4, true, null, null)], allowUnsyncedWork: true);
        try { await deletes.InstallSnapshotV2Async([new(observedItem, 5, false, ["revived"], null)], allowUnsyncedWork: true); throw new Exception("Resurrection accepted"); }
        catch (InvalidDataException) { }
        Check(deletes.ObservedRemoteV2(observedItem) is { Revision: 4, Deleted: true, Tags: null } &&
            deletes.Read(observedItem)!.DesiredTags.SequenceEqual(["local"]), "Tombstone lost local work");
    }
    using (var deletes = new ReplicaStore(observedPath, "owner"))
    {
        Check(deletes.ObservedRemoteV2(observedItem) is { Revision: 4, Deleted: true, Tags: null } &&
            deletes.TombstoneRevisionV2(observedItem) == 4 && deletes.Read(observedItem)!.DesiredTags.SequenceEqual(["local"]),
            "Observed tombstone or local work lost after restart");
    }
    var mediaObservationPath = Path.Combine(root, "delete-observed-media.sqlite");
    var mediaObservationItem = Guid.NewGuid();
    var mediaObservationDir = Path.Combine(root, "observation-media");
    Directory.CreateDirectory(mediaObservationDir);
    var observedMediaStore = new MediaStore(mediaObservationDir);
    var observedMediaId = await observedMediaStore.Put(new MemoryStream(new byte[] { 1, 2, 3 }), 100);
    using (var deletes = new ReplicaStore(mediaObservationPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(mediaObservationItem, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(mediaObservationItem);
        deletes.CompleteDeleteV2(new(op.OperationId, mediaObservationItem, 1, "conflict", 2, false, ["remote"]));
        await deletes.InstallSnapshotV2Async([new(mediaObservationItem, 2, false, ["remote"], null)], allowUnsyncedWork: true);
        try
        {
            await deletes.InstallSnapshotV2Async([new(mediaObservationItem, 2, false, ["remote"],
                new(mediaObservationItem, observedMediaId, "image/png", "different.png"))], observedMediaStore, 100, allowUnsyncedWork: true);
            throw new Exception("Same revision differing media accepted");
        }
        catch (InvalidDataException) { }
        Check(deletes.ReadMedia(mediaObservationItem) is null && deletes.ObservedRemoteV2(mediaObservationItem)!.Revision == 2,
            "Rejected media scan changed state");
    }
    using (var deletes = new ReplicaStore(mediaObservationPath, "owner"))
    {
        try
        {
            await deletes.InstallSnapshotV2Async([new(mediaObservationItem, 2, false, ["remote"],
                new(mediaObservationItem, observedMediaId, "image/png", "different.png"))], observedMediaStore, 100, allowUnsyncedWork: true);
            throw new Exception("Same revision differing media accepted after restart");
        }
        catch (InvalidDataException) { }
        Check(deletes.ReadMedia(mediaObservationItem) is null, "Rejected media persisted after restart");
    }
    var decisionPath = Path.Combine(root, "delete-decisions.sqlite");
    var decisionItem = Guid.NewGuid();
    ReplicaDeleteDecisionV2 stagedDecision;
    using (var deletes = new ReplicaStore(decisionPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(decisionItem, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(decisionItem);
        deletes.Edit(decisionItem, ["local"]);
        deletes.CompleteDeleteV2(new(op.OperationId, decisionItem, 1, "conflict", 2, false, ["remote"]));
        deletes.RecordDeleteDecisionIntentV2(Guid.NewGuid(), op.OperationId, 2, "keep");
        stagedDecision = new(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), decisionItem, "keep", ["local"], 2, false, ["remote"], null);
        Check(!deletes.TryStageDeleteDecisionV2(stagedDecision), "Unknown media accepted");
        await deletes.InstallSnapshotV2Async([new(decisionItem, 2, false, ["remote"], null)], allowUnsyncedWork: true);
        using (var concurrent = new ReplicaStore(decisionPath, "owner"))
        {
            concurrent.Edit(decisionItem, ["changed"]);
            Check(!deletes.TryStageDeleteDecisionV2(stagedDecision), "Stale local tags accepted");
            concurrent.Edit(decisionItem, ["local"]);
            await concurrent.InstallSnapshotV2Async([new(decisionItem, 3, false, ["newer"], null)], allowUnsyncedWork: true);
            Check(!deletes.TryStageDeleteDecisionV2(stagedDecision), "Stale remote revision accepted");
        }
        stagedDecision = stagedDecision with { RemoteRevision = 3, RemoteTags = ["newer"] };
        Check(deletes.TryStageDeleteDecisionV2(stagedDecision), "Current decision rejected");
        Check(deletes.TryStageDeleteDecisionV2(stagedDecision), "Decision replay rejected");
        try { deletes.TryStageDeleteDecisionV2(stagedDecision with { Choice = "delete-latest" }); throw new Exception("Decision mismatch accepted"); }
        catch (InvalidOperationException) { }
        deletes.Edit(decisionItem, ["after"]);
        await deletes.InstallSnapshotV2Async([new(decisionItem, 4, true, null, null)], allowUnsyncedWork: true);
        Check(deletes.TryStageDeleteDecisionV2(stagedDecision), "Persisted replay changed after later state");
        Check(!deletes.TryStageDeleteDecisionV2(stagedDecision with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid() }),
            "Tombstone decision accepted");
        Check(deletes.Read(decisionItem)!.DesiredTags.SequenceEqual(["after"]) && deletes.PendingDeletesV2().Length == 0,
            "Staging applied a decision");
    }
    using (var deletes = new ReplicaStore(decisionPath, "owner"))
    {
        Check(deletes.DeleteDecisionsV2().Single().DecisionId == stagedDecision.DecisionId &&
            deletes.TryStageDeleteDecisionV2(stagedDecision), "Staged decision lost after restart");
        try { deletes.TryStageDeleteDecisionV2(stagedDecision with { RemoteTags = ["different"] }); throw new Exception("Restart mismatch accepted"); }
        catch (InvalidOperationException) { }
    }
    // Legacy lightweight intents cannot be promoted to full CAS payloads.
    var decisionMigrationPath = Path.Combine(root, "delete-decision-migration.sqlite");
    using (var deletes = new ReplicaStore(decisionMigrationPath, "owner"))
    {
        var id = Guid.NewGuid();
        await deletes.InstallSnapshotV2Async([new(id, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(id);
        deletes.CompleteDeleteV2(new(op.OperationId, id, 1, "conflict", 2, false, ["remote"]));
        deletes.RecordDeleteDecisionIntentV2(Guid.NewGuid(), op.OperationId, 2, "keep");
    }
    using (var db = new SqliteConnection($"Data Source={decisionMigrationPath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DROP TABLE ReplicaDeleteDecisionsV2";
        cmd.ExecuteNonQuery();
    }
    using (var deletes = new ReplicaStore(decisionMigrationPath, "owner"))
        Check(deletes.DeleteDecisionIntentsV2().Length == 1 && deletes.DeleteDecisionsV2().Length == 0,
            "Legacy intent was incorrectly promoted to a full decision");
    using (var deletes = new ReplicaStore(decisionMigrationPath, "owner"))
    {
        var oldConflict = deletes.DeleteResultsV2().Single();
        await deletes.InstallSnapshotV2Async([new(oldConflict.ItemId, 2, false, ["remote"], null)], allowUnsyncedWork: true);
        var deleteLatest = new ReplicaDeleteDecisionV2(Guid.NewGuid(), oldConflict.OperationId, Guid.NewGuid(),
            oldConflict.ItemId, "delete-latest", ["base"], 2, false, ["remote"], null);
        Check(deletes.TryStageDeleteDecisionV2(deleteLatest), "Delete-latest intent rejected");
        Check(!deletes.TryStageDeleteDecisionV2(deleteLatest with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), Choice = "keep" }),
            "Competing decision accepted");
        Check(deletes.PendingDeletesV2().Length == 0 && deletes.TombstoneRevisionV2(oldConflict.ItemId) is null,
            "Delete-latest staging sent or applied deletion");
    }
    var supersedePath = Path.Combine(root, "delete-supersede.sqlite");
    var supersedeItem = Guid.NewGuid();
    ReplicaDeleteDecisionV2 earlierDecision;
    ReplicaDeleteDecisionV2 laterDecision;
    using (var deletes = new ReplicaStore(supersedePath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(supersedeItem, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(supersedeItem);
        deletes.Edit(supersedeItem, ["Local"]);
        // The scan and later conflict represent the same tag set with different casing.
        await deletes.InstallSnapshotV2Async([new(supersedeItem, 2, false, ["REMOTE"], null)], allowUnsyncedWork: true);
        deletes.CompleteDeleteV2(new(op.OperationId, supersedeItem, 1, "conflict", 2, false, ["remote"]));
        earlierDecision = new(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), supersedeItem,
            "keep", ["Local"], 2, false, ["REMOTE"], null);
        Check(deletes.TryStageDeleteDecisionV2(earlierDecision), "Case-only equivalent conflict tags rejected");
        laterDecision = earlierDecision with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), Choice = "delete-latest" };
        Check(!deletes.TryStageDeleteDecisionV2(laterDecision), "Current decision superseded without stale state");
        using (var concurrent = new ReplicaStore(supersedePath, "owner"))
            concurrent.Edit(supersedeItem, ["local"]);
        Check(!deletes.TryStageDeleteDecisionV2(laterDecision), "Stale proposed local tags accepted");
        laterDecision = laterDecision with { LocalTags = ["local"] };
        Check(deletes.TryStageDeleteDecisionV2(laterDecision), "Stale decision not superseded after case-only local edit");
        Check(deletes.TryStageDeleteDecisionV2(earlierDecision), "Superseded ID replay rejected");
        try { deletes.TryStageDeleteDecisionV2(earlierDecision with { Choice = "delete-latest" }); throw new Exception("Superseded ID mismatch accepted"); }
        catch (InvalidOperationException) { }
        Check(deletes.DeleteDecisionSupersessionsV2().Single() == new ReplicaDeleteDecisionSupersessionV2(earlierDecision.DecisionId, laterDecision.DecisionId),
            "Supersession link missing");
    }
    using (var deletes = new ReplicaStore(supersedePath, "owner"))
    {
        Check(deletes.DeleteDecisionsV2().Length == 2 && deletes.TryStageDeleteDecisionV2(earlierDecision) &&
            deletes.TryStageDeleteDecisionV2(laterDecision) && deletes.DeleteDecisionSupersessionsV2().Length == 1,
            "Supersession history lost on restart");
        await deletes.InstallSnapshotV2Async([new(supersedeItem, 3, false, ["newer"], null)], allowUnsyncedWork: true);
        var next = laterDecision with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), RemoteRevision = 3, RemoteTags = ["newer"] };
        Check(deletes.TryStageDeleteDecisionV2(next) && deletes.DeleteDecisionSupersessionsV2().Length == 2,
            "Remote change did not allow a new decision");
        Check(deletes.PendingDeletesV2().Length == 0 && deletes.TombstoneRevisionV2(supersedeItem) is null,
            "Supersession applied deletion");
    }
    // A later snapshot may arrive before the immutable response to an earlier
    // delete. Record the older live conflict without replacing the tombstone.
    var delayedPath = Path.Combine(root, "delete-delayed.sqlite");
    var delayedItem = Guid.NewGuid();
    ReplicaDeleteV2 delayed;
    using (var deletes = new ReplicaStore(delayedPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(delayedItem, 1, false, ["base"], null)]);
        delayed = deletes.PrepareDeleteV2(delayedItem);
        deletes.Edit(delayedItem, ["local"]);
        await deletes.InstallSnapshotV2Async([new(delayedItem, 3, true, null, null)], allowUnsyncedWork: true);
    }
    var delayedResult = new ReplicaDeleteResultV2(delayed.OperationId, delayedItem, 1, "conflict", 2, false, ["remote"]);
    using (var deletes = new ReplicaStore(delayedPath, "owner"))
    {
        deletes.CompleteDeleteV2(delayedResult);
        Check(deletes.TombstoneRevisionV2(delayedItem) == 3 && deletes.Read(delayedItem)!.DesiredTags.Contains("local"),
            "Delayed conflict overwrote tombstone or local edit");
    }
    using (var deletes = new ReplicaStore(delayedPath, "owner"))
    {
        deletes.CompleteDeleteV2(delayedResult);
        Check(deletes.DeleteResultsV2().Single().Revision == 2 && deletes.TombstoneRevisionV2(delayedItem) == 3,
            "Delayed result or newer tombstone lost across restart");
        try { deletes.CompleteDeleteV2(delayedResult with { Tags = ["different"] }); throw new Exception("Conflicting duplicate accepted"); }
        catch (InvalidOperationException) { }
        Check(deletes.DeleteResultsV2().Single().Tags.SequenceEqual(["remote"]), "Conflicting duplicate changed stored result");
    }
    using (var deletes = new ReplicaStore(Path.Combine(root, "delete-inconsistent.sqlite"), "owner"))
    {
        var id = Guid.NewGuid();
        await deletes.InstallSnapshotV2Async([new(id, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(id);
        await deletes.InstallSnapshotV2Async([new(id, 2, true, null, null)], allowUnsyncedWork: true);
        try { deletes.CompleteDeleteV2(new(op.OperationId, id, 1, "conflict", 2, false, ["remote"])); throw new Exception("Inconsistent conflict accepted"); }
        catch (InvalidDataException) { }
        Check(deletes.PendingDeletesV2().Single() == op && deletes.TombstoneRevisionV2(id) == 2,
            "Rejected conflict changed state");
    }
    using (var legacy = new ReplicaStore(Path.Combine(root, "delete-legacy.sqlite"), "owner"))
    {
        var id = Guid.NewGuid();
        legacy.Install(id, 1, ["base"]);
        try { legacy.PrepareDeleteV2(id); throw new Exception("V1 delete accepted"); }
        catch (InvalidOperationException) { }
        legacy.Edit(id, ["base", "edit"]);
        var op = legacy.Prepare(id)!;
        legacy.Applied(id, op.Id, 2, ["base", "edit"]);
        Check(legacy.Read(id)!.ServerRevision == 2 && legacy.PendingDeletesV2().Length == 0,
            "Rejected V2 delete changed V1 sync");
    }
    var recoveryDir = Path.Combine(root, "recovery");
    Directory.CreateDirectory(recoveryDir);
    var recoveryStore = new MediaStore(recoveryDir);
    var payload = new byte[] { 4, 5, 6 };
    var recoveryId = await recoveryStore.Put(new MemoryStream(payload), 100);
    File.WriteAllBytes(Path.Combine(recoveryDir, recoveryId), [9, 9]);
    var remoteId = Guid.NewGuid();
    v2Fake.Bytes = payload;
    v2Fake.Json = JsonSerializer.Serialize(new
    {
        Version = 1, HasMore = false, Next = remoteId.ToString("D"),
        Entries = new[] { new { ItemId = remoteId, Revision = 1, Deleted = false, Tags = Array.Empty<string>(),
            Media = new { MediaId = recoveryId, ContentType = "image/png", Name = "x.png" } } }
    });
    using var recoveryReplica = new ReplicaStore(Path.Combine(root, "recovery.sqlite"), "owner");
    var recovery = Activator.CreateInstance(type, v2Api, recoveryReplica, recoveryDir, 100L)!;
    await (Task)pull.Invoke(recovery, ["token", CancellationToken.None])!;
    await recoveryStore.Verify(recoveryId);
    Check(Directory.GetFiles(recoveryDir, ".quarantine-*").Length == 1, "Corrupt bytes not retained");
    v2Fake.Page = after =>
    {
        var start = after.Length == 0 ? 1 : Convert.ToInt32(after[^12..], 16) + 1;
        var values = Enumerable.Range(start, Math.Min(20, 10001 - start + 1)).Select(n => new
        {
            ItemId = Guid.Parse($"00000000-0000-0000-0000-{n:x12}"),
            Revision = 1, Deleted = true, Tags = (string[]?)null, Media = (object?)null
        }).ToArray();
        return JsonSerializer.Serialize(new { Version = 1, HasMore = start + values.Length <= 10001,
            Next = values.Length == 0 ? "" : values[^1].ItemId.ToString("D"), Entries = values });
    };
    try { await Pull(); throw new Exception("Unbounded V2 scan accepted"); }
    catch (InvalidDataException) { }
    // Install verification and contention must yield rather than block a UI thread.
    await SingleThreadContext.Run(async () =>
    {
        using var uiStore = new ReplicaStore(Path.Combine(root, "ui.sqlite"), "owner");
        var uiItem = Guid.NewGuid();
        var uiLease = await uiStore.AcquireLegacySync();
        using var cancelled = new CancellationTokenSource();
        var cancelledTransition = uiStore.InstallSnapshotV2Async([], cancellationToken: cancelled.Token);
        await Task.Yield();
        cancelled.Cancel();
        try { await cancelledTransition; throw new Exception("Waiting transition ignored cancellation"); }
        catch (OperationCanceledException) { }
        uiLease.Dispose();
        using (await uiStore.AcquireLegacySync()) { }
        var waitingLease = await uiStore.AcquireLegacySync();
        var install = uiStore.InstallSnapshotV2Async([
            new(uiItem, 1, false, ["tag"], new(uiItem, mediaId, "image/png", "x.png"))], originals, 100);
        await Task.Yield();
        Check(!install.IsCompleted, "Transition did not wait for V1 lease");
        waitingLease.Dispose();
        await install;
        try { using var denied = await uiStore.AcquireLegacySync(); throw new Exception("Committed V2 mode not enforced"); }
        catch (InvalidOperationException) { }
    }).WaitAsync(TimeSpan.FromSeconds(10));

    // Failed hash verification and a cancelled pull must not switch a V1 replica.
    using var mismatch = new ReplicaStore(Path.Combine(root, "mismatch.sqlite"), "owner");
    File.WriteAllBytes(Path.Combine(recoveryDir, recoveryId), [8, 8, 8]);
    var mismatchItem = Guid.NewGuid();
    try
    {
        await mismatch.InstallSnapshotV2Async([new(mismatchItem, 1, false, [],
            new(mismatchItem, recoveryId, "image/png", "x.png"))], recoveryStore, 100);
        throw new Exception("Mismatched media accepted");
    }
    catch (InvalidDataException) { }
    using (await mismatch.AcquireLegacySync()) { }
    Check(mismatch.Read(mismatchItem) is null, "Failed verification changed snapshot");
    try
    {
        await mismatch.InstallSnapshotV2Async([
            new(mismatchItem, 1, false, ["first"], null),
            new(mismatchItem, 2, true, null, null)]);
        throw new Exception("Invalid transaction accepted");
    }
    catch (InvalidDataException) { }
    Check(mismatch.Read(mismatchItem) is null, "Failed snapshot was partially committed");
    using (await mismatch.AcquireLegacySync()) { }
    using var cancelledScan = new CancellationTokenSource();
    cancelledScan.Cancel();
    try { await (Task)pull.Invoke(downloader, ["token", cancelledScan.Token])!; throw new Exception("Cancelled scan accepted"); }
    catch (OperationCanceledException) { }
    using (await wireReplica.AcquireLegacySync()) { }
    Console.WriteLine("PASS: per-store serialization, cancellation, independent stores and failure recovery");
}

finally
{
    Directory.Delete(root, recursive: true);
}

public class V2FakeApi : DispatchProxy
{
    public string Json = "";
    public byte[] Bytes = [];
    public Func<string, string>? Page;
    protected override object? Invoke(MethodInfo? method, object?[]? args) =>
        method!.Name switch
        {
            nameof(ILocalLibraryApi.ListPageV2) => Task.FromResult(Page?.Invoke((string)args![1]!) ?? Json),
            nameof(ILocalLibraryApi.ReadMedia) => Task.FromResult((long)args![2]! == 0 ? Bytes : Array.Empty<byte>()),
            _ => throw new NotSupportedException(method.Name)
        };
}

public sealed class SingleThreadContext : SynchronizationContext
{
    private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    public override void Post(SendOrPostCallback callback, object? state) => _queue.Add((callback, state));

    public static Task Run(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var context = new SingleThreadContext();
            SetSynchronizationContext(context);
            context.Post(async _ =>
            {
                try { await action(); done.TrySetResult(); }
                catch (Exception error) { done.TrySetException(error); }
                finally { context._queue.CompleteAdding(); }
            }, null);
            foreach (var (callback, state) in context._queue.GetConsumingEnumerable())
                callback(state);
        }) { IsBackground = true };
        thread.Start();
        return done.Task;
    }
}

public class FakeApi : DispatchProxy
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Updates;
    public bool FailNext;
    public Guid LastOperation;
    public Guid LastFailedOperation;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        return method!.Name switch
        {
            nameof(ILocalLibraryApi.UpdateTags) => Update(args!),
            nameof(ILocalLibraryApi.ListPage) => Task.FromResult("""{"Version":1,"HasMore":false,"Next":"","Entries":[]}"""),
            _ => throw new NotSupportedException(method.Name),
        };
    }

    private async Task<string> Update(object?[] args)
    {
        var call = Interlocked.Increment(ref Updates);
        LastOperation = (Guid)args[1]!;
        if (call == 1)
        {
            Entered.TrySetResult();
            await Release.Task;
        }
        if (FailNext)
        {
            FailNext = false;
            LastFailedOperation = LastOperation;
            throw new InvalidDataException("Simulated failure");
        }
        var revision = (long)args[3]! + 1;
        var tags = (string[])args[4]!;
        return JsonSerializer.Serialize(new { Status = "applied", Revision = revision, Base = Array.Empty<string>(), Local = tags, Remote = tags, Value = tags });
    }
}
