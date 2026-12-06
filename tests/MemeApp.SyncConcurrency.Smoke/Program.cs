using System.Reflection;
using System.Text.Json;
using MemeApp.Local.Contracts;
using MemeApp.Sync;
using MemeApp.Sync.Client;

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
