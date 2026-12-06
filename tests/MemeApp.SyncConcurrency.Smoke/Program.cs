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
    foreach (var choice in new[] { "keep", "delete-latest" })
    foreach (var media in new ReplicaMedia?[] { null, new(Guid.Parse("10000000-0000-0000-0000-000000000001"), "hash", "image/png", "мем \"x\"") })
    {
        var id = media?.ItemId ?? Guid.NewGuid();
        var old = new LegacyDeleteDecision(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), id, choice,
            ["base", "мем"], 7, false, ["remote"], media);
        var current = new ReplicaDeleteDecisionV2(old.DecisionId, old.ConflictOperationId, old.ResolutionOperationId,
            old.ItemId, old.Choice, old.LocalTags, old.RemoteRevision, old.RemoteDeleted, old.RemoteTags, old.RemoteMedia);
        var oldJson = JsonSerializer.Serialize(old);
        Check(JsonSerializer.Serialize(current) == oldJson, "Ordinary decision serialization changed old bytes or ordering");
        var explicitNull = oldJson[..^1] + ",\"ChosenTags\":null}";
        Check(JsonSerializer.Serialize(JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(oldJson)) == oldJson &&
            JsonSerializer.Serialize(JsonSerializer.Deserialize<ReplicaDeleteDecisionV2>(explicitNull)) == oldJson,
            "Old or explicit-null payload not readable");
    }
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
    using (var db = new SqliteConnection($"Data Source={supersedePath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE ReplicaDeleteDecisionsV2 SET Payload = json_set(Payload, '$.ChosenTags', NULL) WHERE DecisionId = $id";
        cmd.Parameters.AddWithValue("$id", earlierDecision.DecisionId.ToString("D"));
        cmd.ExecuteNonQuery();
    }
    using (var deletes = new ReplicaStore(supersedePath, "owner"))
        Check(deletes.TryStageDeleteDecisionV2(earlierDecision), "Pre-manual decision replay rejected");
    using (var db = new SqliteConnection($"Data Source={supersedePath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Payload FROM ReplicaDeleteDecisionsV2 WHERE DecisionId = $id";
        cmd.Parameters.AddWithValue("$id", earlierDecision.DecisionId.ToString("D"));
        var old = new LegacyDeleteDecision(earlierDecision.DecisionId, earlierDecision.ConflictOperationId,
            earlierDecision.ResolutionOperationId, earlierDecision.ItemId, earlierDecision.Choice,
            earlierDecision.LocalTags, earlierDecision.RemoteRevision, earlierDecision.RemoteDeleted,
            earlierDecision.RemoteTags, earlierDecision.RemoteMedia);
        Check((string)cmd.ExecuteScalar()! == JsonSerializer.Serialize(old), "Explicit-null migration broke old binary byte comparison");
    }
    var applyPath = Path.Combine(root, "delete-apply.sqlite");
    var keepItem = Guid.NewGuid();
    var deleteLatestItem = Guid.NewGuid();
    ReplicaDeleteDecisionV2 keepDecision;
    ReplicaDeleteDecisionV2 deleteDecision;
    ReplicaDeleteResultV2 oldKeepResponse;
    ReplicaDeleteResultV2 oldDeleteResponse;
    using (var deletes = new ReplicaStore(applyPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(keepItem, 1, false, ["base"], null), new(deleteLatestItem, 1, false, ["base"], null)]);
        var keepOp = deletes.PrepareDeleteV2(keepItem);
        var deleteOp = deletes.PrepareDeleteV2(deleteLatestItem);
        deletes.Edit(keepItem, ["base", "keep-local"]);
        deletes.Edit(deleteLatestItem, ["delete-local"]);
        oldKeepResponse = new(keepOp.OperationId, keepItem, 1, "conflict", 2, false, ["base", "remote"]);
        oldDeleteResponse = new(deleteOp.OperationId, deleteLatestItem, 1, "conflict", 2, false, ["remote"]);
        deletes.CompleteDeleteV2(oldKeepResponse);
        deletes.CompleteDeleteV2(oldDeleteResponse);
        await deletes.InstallSnapshotV2Async([new(keepItem, 2, false, ["base", "remote"], null), new(deleteLatestItem, 2, false, ["remote"], null)], allowUnsyncedWork: true);
        keepDecision = new(Guid.NewGuid(), keepOp.OperationId, Guid.NewGuid(), keepItem, "keep", ["base", "keep-local"], 2, false, ["base", "remote"], null);
        deleteDecision = new(Guid.NewGuid(), deleteOp.OperationId, Guid.NewGuid(), deleteLatestItem, "delete-latest", ["delete-local"], 2, false, ["remote"], null);
        Check(deletes.TryStageDeleteDecisionV2(keepDecision) && deletes.TryStageDeleteDecisionV2(deleteDecision), "Apply decisions not staged");
        using var concurrent = new ReplicaStore(applyPath, "owner");
        var applications = await Task.WhenAll(Task.Run(() => deletes.ApplyDeleteDecisionV2(keepDecision.DecisionId)),
            Task.Run(() => concurrent.ApplyDeleteDecisionV2(keepDecision.DecisionId)));
        Check(applications[0] == applications[1] && applications[0].Status == "keep", "Concurrent apply not idempotent");
        Check(deletes.Read(keepItem)!.ServerRevision == 2 && deletes.Read(keepItem)!.DesiredTags.SequenceEqual(["base", "keep-local", "remote"]),
            "Keep lost local edits or remote base");
        var application = concurrent.ApplyDeleteDecisionV2(deleteDecision.DecisionId);
        Check(application.Status == "delete-latest" && application.DeleteOperationId == deleteDecision.ResolutionOperationId,
            "Delete-latest operation not queued");
        Check(deletes.PendingDeletesV2().Single() == new ReplicaDeleteV2(deleteDecision.ResolutionOperationId, deleteLatestItem, 2),
            "Queued delete has incorrect identity or base");
        deletes.CompleteDeleteV2(oldKeepResponse);
        deletes.CompleteDeleteV2(oldDeleteResponse);
        Check(deletes.DeleteResultsV2().Length == 2 && deletes.Read(deleteLatestItem)!.DesiredTags.SequenceEqual(["delete-local"]),
            "Late response lost history or local work");
    }
    using (var deletes = new ReplicaStore(applyPath, "owner"))
    {
        Check(deletes.ApplyDeleteDecisionV2(keepDecision.DecisionId).Status == "keep" &&
            deletes.ApplyDeleteDecisionV2(deleteDecision.DecisionId).DeleteOperationId == deleteDecision.ResolutionOperationId,
            "Application receipt lost after restart");
        var queued = deletes.PendingDeletesV2().Single();
        deletes.Edit(deleteLatestItem, ["later-edit"]);
        deletes.CompleteDeleteV2(new(queued.OperationId, queued.ItemId, queued.BaseRevision, "applied", 3, true, ["remote"]));
        Check(deletes.TombstoneRevisionV2(deleteLatestItem) == 3 && deletes.Read(deleteLatestItem)!.DesiredTags.SequenceEqual(["later-edit"]),
            "Applied delete lost tombstone or later local edit");
    }
    var staleApplyPath = Path.Combine(root, "delete-apply-stale.sqlite");
    using (var deletes = new ReplicaStore(staleApplyPath, "owner"))
    {
        var id = Guid.NewGuid();
        await deletes.InstallSnapshotV2Async([new(id, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(id);
        deletes.CompleteDeleteV2(new(op.OperationId, id, 1, "conflict", 2, false, ["remote"]));
        await deletes.InstallSnapshotV2Async([new(id, 2, false, ["remote"], null)], allowUnsyncedWork: true);
        var decision = new ReplicaDeleteDecisionV2(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), id, "delete-latest", ["base"], 2, false, ["remote"], null);
        Check(deletes.TryStageDeleteDecisionV2(decision), "Stale-test decision not staged");
        deletes.Edit(id, ["changed"]);
        Check(deletes.ApplyDeleteDecisionV2(decision.DecisionId).Status == "stale", "Local change did not invalidate application");
        var next = decision with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), LocalTags = ["changed"] };
        Check(deletes.TryStageDeleteDecisionV2(next), "Replacement decision rejected");
        await deletes.InstallSnapshotV2Async([new(id, 3, false, ["newer"], null)], allowUnsyncedWork: true);
        Check(deletes.ApplyDeleteDecisionV2(next.DecisionId).Status == "stale", "Remote change did not invalidate application");
        var third = next with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), RemoteRevision = 3, RemoteTags = ["newer"] };
        Check(deletes.TryStageDeleteDecisionV2(third), "Third decision rejected");
        deletes.Edit(id, ["changed-again"]);
        var fourth = third with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), LocalTags = ["changed-again"] };
        Check(deletes.TryStageDeleteDecisionV2(fourth), "Fourth decision rejected");
        Check(deletes.ApplyDeleteDecisionV2(third.DecisionId).Status == "superseded", "Superseded decision applied");
        Check(deletes.ApplyDeleteDecisionV2(decision.DecisionId).Status == "stale", "Saved stale receipt changed");
        await deletes.InstallSnapshotV2Async([new(id, 4, true, null, null)], allowUnsyncedWork: true);
        Check(deletes.ApplyDeleteDecisionV2(fourth.DecisionId).Status == "stale" &&
            deletes.TombstoneRevisionV2(id) == 4 && deletes.Read(id)!.DesiredTags.SequenceEqual(["changed-again"]),
            "Tombstone application was unsafe");
    }
    var renewedConflictPath = Path.Combine(root, "delete-renewed-conflict.sqlite");
    ReplicaDeleteDecisionV2 renewedDecision;
    using (var deletes = new ReplicaStore(renewedConflictPath, "owner"))
    {
        var id = Guid.NewGuid();
        await deletes.InstallSnapshotV2Async([new(id, 1, false, ["base"], null)]);
        var op = deletes.PrepareDeleteV2(id);
        deletes.CompleteDeleteV2(new(op.OperationId, id, 1, "conflict", 2, false, ["remote"]));
        await deletes.InstallSnapshotV2Async([new(id, 2, false, ["remote"], null)], allowUnsyncedWork: true);
        renewedDecision = new(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), id, "delete-latest", ["base"], 2, false, ["remote"], null);
        Check(deletes.TryStageDeleteDecisionV2(renewedDecision), "Renewed conflict decision not staged");
        deletes.ApplyDeleteDecisionV2(renewedDecision.DecisionId);
        var queued = deletes.PendingDeletesV2().Single();
        deletes.CompleteDeleteV2(new(queued.OperationId, id, 2, "conflict", 3, false, ["concurrent"]));
        Check(deletes.DeleteResultsV2().Length == 2 && deletes.ObservedRemoteV2(id)!.Revision == 3 &&
            deletes.Read(id)!.DesiredTags.SequenceEqual(["base"]), "Newer server conflict lost state");
    }
    using (var deletes = new ReplicaStore(renewedConflictPath, "owner"))
        Check(deletes.ApplyDeleteDecisionV2(renewedDecision.DecisionId).Status == "delete-latest" &&
            deletes.DeleteResultsV2().Length == 2, "Renewed conflict or application receipt lost on restart");
    var mergeKeepPath = Path.Combine(root, "delete-keep-merge.sqlite");
    var noEditItem = Guid.NewGuid();
    var ambiguousItem = Guid.NewGuid();
    var returnItem = Guid.NewGuid();
    ReplicaDeleteDecisionV2 noEditDecision;
    ReplicaDeleteDecisionV2 ambiguousDecision;
    ReplicaDeleteDecisionV2 firstReturnDecision;
    ReplicaDeleteDecisionV2 secondReturnDecision;
    using (var deletes = new ReplicaStore(mergeKeepPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(noEditItem, 1, false, ["old"], null),
            new(ambiguousItem, 1, false, ["old"], null), new(returnItem, 1, false, ["base"], null)]);
        var noEditOp = deletes.PrepareDeleteV2(noEditItem);
        var ambiguousOp = deletes.PrepareDeleteV2(ambiguousItem);
        var returnOp = deletes.PrepareDeleteV2(returnItem);
        deletes.Edit(ambiguousItem, ["local-rename"]);
        deletes.CompleteDeleteV2(new(noEditOp.OperationId, noEditItem, 1, "conflict", 2, false, ["new"]));
        deletes.CompleteDeleteV2(new(ambiguousOp.OperationId, ambiguousItem, 1, "conflict", 2, false, ["remote-rename"]));
        deletes.CompleteDeleteV2(new(returnOp.OperationId, returnItem, 1, "conflict", 2, false, ["base", "remote"]));
        await deletes.InstallSnapshotV2Async([new(noEditItem, 2, false, ["new"], null),
            new(ambiguousItem, 2, false, ["remote-rename"], null),
            new(returnItem, 2, false, ["base", "remote"], null)], allowUnsyncedWork: true);
        noEditDecision = new(Guid.NewGuid(), noEditOp.OperationId, Guid.NewGuid(), noEditItem, "keep", ["old"], 2, false, ["new"], null);
        ambiguousDecision = new(Guid.NewGuid(), ambiguousOp.OperationId, Guid.NewGuid(), ambiguousItem, "keep", ["local-rename"], 2, false, ["remote-rename"], null);
        firstReturnDecision = new(Guid.NewGuid(), returnOp.OperationId, Guid.NewGuid(), returnItem, "keep", ["base"], 2, false, ["base", "remote"], null);
        Check(deletes.TryStageDeleteDecisionV2(noEditDecision) && deletes.TryStageDeleteDecisionV2(ambiguousDecision) &&
            deletes.TryStageDeleteDecisionV2(firstReturnDecision), "Merge decisions not staged");
        Check(deletes.ApplyDeleteDecisionV2(noEditDecision.DecisionId).Status == "keep" &&
            deletes.Read(noEditItem)!.DesiredTags.SequenceEqual(["new"]), "Keep turned remote edit into deletion");
        Check(deletes.ApplyDeleteDecisionV2(ambiguousDecision.DecisionId).Status == "merge-conflict" &&
            deletes.Read(ambiguousItem)!.DesiredTags.SequenceEqual(["local-rename"]) &&
            deletes.Read(ambiguousItem)!.ServerTags.SequenceEqual(["old"]) &&
            deletes.DeleteResultsV2().Any(x => x.OperationId == ambiguousOp.OperationId && x.Tags.SequenceEqual(["remote-rename"])),
            "Ambiguous rename was not preserved");
        deletes.Edit(returnItem, ["other"]);
        Check(deletes.ApplyDeleteDecisionV2(firstReturnDecision.DecisionId).Status == "stale", "Expected stale receipt missing");
        deletes.Edit(returnItem, ["base"]);
        secondReturnDecision = firstReturnDecision with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid() };
        Check(deletes.TryStageDeleteDecisionV2(secondReturnDecision), "A-B-A decision could not be restaged");
        Check(deletes.ApplyDeleteDecisionV2(secondReturnDecision.DecisionId).Status == "keep" &&
            deletes.Read(returnItem)!.DesiredTags.SequenceEqual(["base", "remote"]) &&
            deletes.ApplyDeleteDecisionV2(firstReturnDecision.DecisionId).Status == "stale",
            "A-B-A resolution or old receipt incorrect");
    }
    using (var deletes = new ReplicaStore(mergeKeepPath, "owner"))
    {
        Check(deletes.Read(noEditItem)!.DesiredTags.SequenceEqual(["new"]) &&
            deletes.ApplyDeleteDecisionV2(ambiguousDecision.DecisionId).Status == "merge-conflict" &&
            deletes.ApplyDeleteDecisionV2(firstReturnDecision.DecisionId).Status == "stale" &&
            deletes.ApplyDeleteDecisionV2(secondReturnDecision.DecisionId).Status == "keep",
            "Merge results or receipts lost on restart");
        var alternative = ambiguousDecision with
        {
            DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), Choice = "delete-latest"
        };
        Check(deletes.TryStageDeleteDecisionV2(alternative) &&
            deletes.ApplyDeleteDecisionV2(alternative.DecisionId).Status == "delete-latest" &&
            deletes.ApplyDeleteDecisionV2(ambiguousDecision.DecisionId).Status == "merge-conflict",
            "Merge conflict could not be replaced by delete-latest");
    }
    var ancestryPath = Path.Combine(root, "delete-local-ancestry.sqlite");
    var ancestryItem = Guid.NewGuid();
    ReplicaDeleteDecisionV2 ancestryFirst;
    using (var deletes = new ReplicaStore(ancestryPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(ancestryItem, 1, false, ["a"], null)]);
        var op = deletes.PrepareDeleteV2(ancestryItem);
        deletes.CompleteDeleteV2(new(op.OperationId, ancestryItem, 1, "conflict", 2, false, ["a", "b"]));
        await deletes.InstallSnapshotV2Async([new(ancestryItem, 2, false, ["a", "b"], null)], allowUnsyncedWork: true);
        ancestryFirst = new(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), ancestryItem, "delete-latest", ["a"], 2, false, ["a", "b"], null);
        Check(deletes.TryStageDeleteDecisionV2(ancestryFirst) && deletes.ApplyDeleteDecisionV2(ancestryFirst.DecisionId).Status == "delete-latest",
            "Ancestry delete not staged");
    }
    using (var deletes = new ReplicaStore(ancestryPath, "owner"))
    {
        var op = deletes.PendingDeletesV2().Single();
        deletes.CompleteDeleteV2(new(op.OperationId, ancestryItem, 2, "conflict", 3, false, ["a", "b", "c"]));
        await deletes.InstallSnapshotV2Async([new(ancestryItem, 3, false, ["a", "b", "c"], null)], allowUnsyncedWork: true);
        var keep = new ReplicaDeleteDecisionV2(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), ancestryItem, "keep", ["a"], 3, false, ["a", "b", "c"], null);
        Check(deletes.TryStageDeleteDecisionV2(keep) && deletes.ApplyDeleteDecisionV2(keep.DecisionId).Status == "keep" &&
            deletes.Read(ancestryItem)!.DesiredTags.SequenceEqual(["a", "b", "c"]),
            "Renewed conflict lost remote tags due to advanced base");
    }
    using (var deletes = new ReplicaStore(ancestryPath, "owner"))
        Check(deletes.Read(ancestryItem)!.DesiredTags.SequenceEqual(["a", "b", "c"]) &&
            deletes.ApplyDeleteDecisionV2(ancestryFirst.DecisionId).Status == "delete-latest",
            "Ancestry merge or prior receipt lost after restart");
    var legacyAncestryPath = Path.Combine(root, "delete-legacy-ancestry.sqlite");
    var legacyAncestryItem = Guid.NewGuid();
    ReplicaDeleteDecisionV2 manualLegacyDecision;
    using (var deletes = new ReplicaStore(legacyAncestryPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(legacyAncestryItem, 1, false, ["a"], null)]);
        var op = deletes.PrepareDeleteV2(legacyAncestryItem);
        deletes.CompleteDeleteV2(new(op.OperationId, legacyAncestryItem, 1, "conflict", 2, false, ["a", "b"]));
        await deletes.InstallSnapshotV2Async([new(legacyAncestryItem, 2, false, ["a", "b"], null)], allowUnsyncedWork: true);
        var decision = new ReplicaDeleteDecisionV2(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), legacyAncestryItem,
            "delete-latest", ["a"], 2, false, ["a", "b"], null);
        Check(deletes.TryStageDeleteDecisionV2(decision), "Legacy ancestry decision not staged");
        deletes.ApplyDeleteDecisionV2(decision.DecisionId);
    }
    using (var db = new SqliteConnection($"Data Source={legacyAncestryPath};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DROP TABLE ReplicaDeleteLocalBaseV2";
        cmd.ExecuteNonQuery();
    }
    using (var deletes = new ReplicaStore(legacyAncestryPath, "owner"))
    {
        var op = deletes.PendingDeletesV2().Single();
        deletes.CompleteDeleteV2(new(op.OperationId, legacyAncestryItem, 2, "conflict", 3, false, ["a", "b", "c"]));
        await deletes.InstallSnapshotV2Async([new(legacyAncestryItem, 3, false, ["a", "b", "c"], null)], allowUnsyncedWork: true);
        var keep = new ReplicaDeleteDecisionV2(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), legacyAncestryItem,
            "keep", ["a"], 3, false, ["a", "b", "c"], null);
        Check(deletes.TryStageDeleteDecisionV2(keep) && deletes.ApplyDeleteDecisionV2(keep.DecisionId).Status == "merge-conflict" &&
            deletes.Read(legacyAncestryItem)!.DesiredTags.SequenceEqual(["a"]),
            "Missing legacy ancestry was guessed");
        var manual = keep with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(),
            Choice = "manual-keep", ChosenTags = ["a", "b", "c"] };
        Check(deletes.TryStageDeleteDecisionV2(manual), "Manual decision after unknown ancestry rejected");
        using (var concurrent = new ReplicaStore(legacyAncestryPath, "owner"))
            concurrent.Edit(legacyAncestryItem, ["a", "x"]);
        Check(deletes.ApplyDeleteDecisionV2(manual.DecisionId).Status == "stale", "Manual choice ignored local change");
        var next = manual with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(),
            LocalTags = ["a", "x"], ChosenTags = ["a", "b", "c", "x"] };
        Check(deletes.TryStageDeleteDecisionV2(next), "Revised manual decision rejected");
        await deletes.InstallSnapshotV2Async([new(legacyAncestryItem, 4, false, ["a", "b", "c", "d"], null)], allowUnsyncedWork: true);
        Check(deletes.ApplyDeleteDecisionV2(next.DecisionId).Status == "stale", "Manual choice ignored remote change");
        manualLegacyDecision = next with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(),
            RemoteRevision = 4, RemoteTags = ["a", "b", "c", "d"], ChosenTags = ["a", "b", "c", "d", "x"] };
        Check(deletes.TryStageDeleteDecisionV2(manualLegacyDecision) &&
            deletes.ApplyDeleteDecisionV2(manualLegacyDecision.DecisionId).Status == "manual-keep" &&
            deletes.Read(legacyAncestryItem)!.DesiredTags.SequenceEqual(["a", "b", "c", "d", "x"]) &&
            deletes.Read(legacyAncestryItem)!.ServerTags.SequenceEqual(["a", "b", "c", "d"]) &&
            deletes.DeleteResultsV2().Length == 2 && deletes.PendingDeletesV2().Length == 0,
            "Manual keep did not preserve chosen tags or history");
    }
    using (var deletes = new ReplicaStore(legacyAncestryPath, "owner"))
    {
        Check(deletes.TryStageDeleteDecisionV2(manualLegacyDecision) &&
            deletes.ApplyDeleteDecisionV2(manualLegacyDecision.DecisionId).Status == "manual-keep" &&
            deletes.DeleteDecisionsV2().Single(x => x.DecisionId == manualLegacyDecision.DecisionId)
                .ChosenTags!.SequenceEqual(["a", "b", "c", "d", "x"]) &&
            deletes.ManualKeepAuditV2(manualLegacyDecision.DecisionId) is { PreviousRevision: 2, PreviousServerTags: ["a", "b"] } &&
            deletes.TombstoneRevisionV2(legacyAncestryItem) is null,
            "Manual receipt or chosen tags lost after restart");
        try { deletes.TryStageDeleteDecisionV2(manualLegacyDecision with { ChosenTags = ["different"] }); throw new Exception("Manual replay mismatch accepted"); }
        catch (InvalidOperationException) { }
    }
    var overflowPath = Path.Combine(root, "delete-merge-overflow.sqlite");
    var overflowItem = Guid.NewGuid();
    var localMany = Enumerable.Range(0, 60).Select(i => $"local-{i:00}").ToArray();
    var remoteMany = Enumerable.Range(0, 60).Select(i => $"remote-{i:00}").ToArray();
    ReplicaDeleteDecisionV2 overflowKeep;
    using (var deletes = new ReplicaStore(overflowPath, "owner"))
    {
        await deletes.InstallSnapshotV2Async([new(overflowItem, 1, false, [], null)]);
        var op = deletes.PrepareDeleteV2(overflowItem);
        deletes.Edit(overflowItem, localMany);
        deletes.CompleteDeleteV2(new(op.OperationId, overflowItem, 1, "conflict", 2, false, remoteMany));
        await deletes.InstallSnapshotV2Async([new(overflowItem, 2, false, remoteMany, null)], allowUnsyncedWork: true);
        overflowKeep = new(Guid.NewGuid(), op.OperationId, Guid.NewGuid(), overflowItem, "keep", localMany, 2, false, remoteMany, null);
        Check(deletes.TryStageDeleteDecisionV2(overflowKeep) && deletes.ApplyDeleteDecisionV2(overflowKeep.DecisionId).Status == "merge-conflict" &&
            deletes.Read(overflowItem)!.DesiredTags.SequenceEqual(localMany), "Oversized merge did not fail safely");
    }
    using (var deletes = new ReplicaStore(overflowPath, "owner"))
    {
        var alternative = overflowKeep with { DecisionId = Guid.NewGuid(), ResolutionOperationId = Guid.NewGuid(), Choice = "delete-latest" };
        Check(deletes.ApplyDeleteDecisionV2(overflowKeep.DecisionId).Status == "merge-conflict" &&
            deletes.TryStageDeleteDecisionV2(alternative) && deletes.ApplyDeleteDecisionV2(alternative.DecisionId).Status == "delete-latest" &&
            deletes.Read(overflowItem)!.DesiredTags.SequenceEqual(localMany), "Oversized merge alternative failed after restart");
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

public sealed record LegacyDeleteDecision(Guid DecisionId, Guid ConflictOperationId, Guid ResolutionOperationId,
    Guid ItemId, string Choice, string[] LocalTags, long RemoteRevision, bool RemoteDeleted,
    string[]? RemoteTags, ReplicaMedia? RemoteMedia);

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
