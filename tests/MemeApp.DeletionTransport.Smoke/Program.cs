using MemeApp.Library.Server;
using MemeApp.Sync;
using MemeApp.Sync.Client;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

var root = Path.Combine(Path.GetTempPath(), "memeapp-delete-transport-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
const string plainServer = "127.0.0.1:35544";
const string pinnedServer = "127.0.0.1:35545:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
using var server = new LibraryStore(Path.Combine(root, "server.sqlite"));
var id = Guid.NewGuid();
server.Create("alice", Guid.NewGuid(), id, ["base"]);
server.Create("bob", Guid.NewGuid(), id, ["base"]);
var conflictId = Guid.NewGuid();
server.Create("alice", Guid.NewGuid(), conflictId, ["base"]);
server.UpdateTags("alice", Guid.NewGuid(), conflictId, 1, ["remote"]);
var path = Path.Combine(root, "replica.sqlite");
ReplicaDeleteV2 request;
using (var replica = new ReplicaStore(path, plainServer + "/alice"))
{
    await replica.InstallSnapshotV2Async([new(id, 1, false, ["base"], null)]);
    request = replica.PrepareDeleteV2(id);
    var before = server.ListPageV2("bob", "", 10);
    try { await new ReplicaDeleteSynchronizerV2(new HarnessTransport(server), replica).Push("bob-token"); throw new Exception("Wrong account accepted"); }
    catch (UnauthorizedAccessException) { }
    var after = server.ListPageV2("bob", "", 10);
    Check(after.Version == before.Version && server.Read("bob", id)!.Value.Revision == 1
        && replica.PendingDeletesV2().Single() == request, "Wrong account mutated server or replica");
    var transport = new HarnessTransport(server) { LoseResponse = true };
    try { await new ReplicaDeleteSynchronizerV2(transport, replica).Push("alice-token"); throw new Exception("Expected lost response"); }
    catch (IOException) { }
    Check(replica.PendingDeletesV2().Single() == request, "Lost response changed pending operation");
}
using (var replica = new ReplicaStore(path, plainServer + "/alice"))
{
    var transport = new HarnessTransport(server);
    await new ReplicaDeleteSynchronizerV2(transport, replica).Push("alice-token");
    Check(transport.Last == request && replica.TombstoneRevisionV2(id) == 2, "Retry was not idempotent");
    var old = replica.DeleteResultsV2().Single();
    replica.CompleteDeleteV2(old); // late duplicate
    Check(server.Read("bob", id)!.Value.Tags.SequenceEqual(["base"]), "Owner isolation failed");
}

using (var replica = new ReplicaStore(Path.Combine(root, "conflict.sqlite"), plainServer + "/alice"))
{
    await replica.InstallSnapshotV2Async([new(conflictId, 1, false, ["base"], null)]);
    var pending = replica.PrepareDeleteV2(conflictId);
    var transport = new HarnessTransport(server);
    try { await new ReplicaDeleteSynchronizerV2(transport, replica).Push("invalid"); throw new Exception("Unauthorized accepted"); }
    catch (UnauthorizedAccessException) { }
    Check(replica.PendingDeletesV2().Single() == pending, "Unauthorized request changed state");
    foreach (var tags in new string[][] { new string[101], [new string('x', 101)], [null!] })
    {
        transport.OverrideTags = tags;
        try { await new ReplicaDeleteSynchronizerV2(transport, replica).Push("alice-token"); throw new Exception("Invalid tags accepted"); }
        catch (InvalidDataException) { }
        Check(replica.PendingDeletesV2().Single() == pending && replica.DeleteResultsV2().Length == 0, "Invalid response persisted");
    }
    transport.OverrideTags = null;
    using var cts = new CancellationTokenSource();
    transport.AfterCommit = cts.Cancel;
    try { await new ReplicaDeleteSynchronizerV2(transport, replica).Push("alice-token", cts.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { }
    Check(replica.PendingDeletesV2().Single() == pending, "Cancellation lost pending request");
    transport.AfterCommit = null;
    await new ReplicaDeleteSynchronizerV2(transport, replica).Push("alice-token");
    var result = replica.DeleteResultsV2().Single();
    Check(result.Status == "conflict" && result.Revision == 2 && result.Tags.SequenceEqual(["remote"]), "Conflict not retained");
    replica.CompleteDeleteV2(result);
}

// Same-instance passes wait; a cancelled waiter never reaches the transport.
var concurrentId = Guid.NewGuid();
using (var replica = new ReplicaStore(Path.Combine(root, "concurrent.sqlite"), plainServer + "/alice"))
{
    await replica.InstallSnapshotV2Async([new(concurrentId, 1, false, ["base"], null)]);
    var pending = replica.PrepareDeleteV2(concurrentId);
    var blocked = new BlockingTransport();
    var sync = new ReplicaDeleteSynchronizerV2(blocked, replica);
    var first = sync.Push("token");
    await blocked.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
    using var cts = new CancellationTokenSource();
    var cancelled = sync.Push("token", cts.Token);
    var second = sync.Push("token");
    cts.Cancel();
    try { await cancelled; throw new Exception("Waiter cancellation ignored"); }
    catch (OperationCanceledException) { }
    Check(blocked.Calls == 1 && !second.IsCompleted, "Passes overlapped");
    blocked.Release.SetResult();
    await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
    Check(blocked.Calls == 1 && replica.DeleteResultsV2().Single().OperationId == pending.OperationId, "Concurrent retry duplicated send");
}

// Exact decorated account bindings, including pin and subject. An untrusted
// request cannot select a different server identity or subject.
foreach (var serverKey in new[] { plainServer, pinnedServer })
{
    var suffix = Guid.NewGuid().ToString("N");
    using var isolated = new LibraryStore(Path.Combine(root, "server-" + suffix + ".sqlite"));
    var target = Guid.NewGuid();
    isolated.Create("alice", Guid.NewGuid(), target, ["base"]);
    isolated.Create("bob", Guid.NewGuid(), target, ["base"]);
    using var replica = new ReplicaStore(Path.Combine(root, "replica-" + suffix + ".sqlite"), serverKey + "/alice");
    await replica.InstallSnapshotV2Async([new(target, 1, false, ["base"], null)]);
    var pending = replica.PrepareDeleteV2(target);
    var wrongKeys = new[] { serverKey == plainServer ? pinnedServer : plainServer,
        "127.0.0.1:35545:BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB", "other.example:35544" };
    foreach (var wrongServer in wrongKeys)
    {
        var before = isolated.ListPageV2("alice", "", 10).Version;
        try { await new ReplicaDeleteSynchronizerV2(new HarnessTransport(isolated, wrongServer), replica).Push("alice-token"); throw new Exception("Wrong server accepted"); }
        catch (UnauthorizedAccessException) { }
        Check(isolated.ListPageV2("alice", "", 10).Version == before && replica.PendingDeletesV2().Single() == pending,
            "Wrong server changed state");
    }
    try { await new ReplicaDeleteSynchronizerV2(new HarnessTransport(isolated, serverKey), replica).Push("bob-token"); throw new Exception("Wrong user accepted"); }
    catch (UnauthorizedAccessException) { }
    Check(isolated.Read("bob", target)!.Value.Revision == 1 && isolated.Read("alice", target)!.Value.Revision == 1,
        "Wrong user changed state");
    await new ReplicaDeleteSynchronizerV2(new HarnessTransport(isolated, serverKey), replica).Push("alice-token");
    Check(replica.TombstoneRevisionV2(target) == 2, "Matching decorated binding rejected");
}
Console.WriteLine("Experimental deletion transport smoke passed.");

// Deliberately isolated: fake authentication, not a network or production endpoint.
sealed class HarnessTransport(LibraryStore store, string trustedServerKey = "127.0.0.1:35544") : IReplicaDeleteTransportV2
{
    public bool LoseResponse { get; set; }
    public Action? AfterCommit { get; set; }
    public string[]? OverrideTags { get; set; }
    public ReplicaDeleteV2? Last { get; private set; }

    public Task<ReplicaDeleteResultV2> Delete(string token, string expectedReplicaAccountKey, ReplicaDeleteV2 request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = token switch { "alice-token" => "alice", "bob-token" => "bob", _ => throw new UnauthorizedAccessException() };
        DeletionResultV2 result;
        lock (store)
        {
            if (!StringComparer.Ordinal.Equals(trustedServerKey + "/" + owner, expectedReplicaAccountKey))
                throw new UnauthorizedAccessException();
            cancellationToken.ThrowIfCancellationRequested();
            Last = request;
            result = store.DeleteV2(owner, request.OperationId, request.ItemId, request.BaseRevision);
        }
        AfterCommit?.Invoke();
        if (LoseResponse) throw new IOException("Simulated lost response");
        return Task.FromResult(new ReplicaDeleteResultV2(request.OperationId, request.ItemId, request.BaseRevision,
            result.Status, result.Revision, result.Deleted, OverrideTags ?? result.Tags));
    }
}

sealed class BlockingTransport : IReplicaDeleteTransportV2
{
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Calls { get; private set; }
    public async Task<ReplicaDeleteResultV2> Delete(string token, string expectedAccountId, ReplicaDeleteV2 request, CancellationToken cancellationToken)
    {
        Calls++;
        Entered.SetResult();
        await Release.Task.WaitAsync(cancellationToken);
        return new(request.OperationId, request.ItemId, request.BaseRevision, "applied", 2, true, ["base"]);
    }
}
