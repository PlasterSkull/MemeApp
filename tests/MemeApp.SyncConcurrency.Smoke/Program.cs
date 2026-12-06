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
    Console.WriteLine("PASS: per-store serialization, cancellation, independent stores and failure recovery");
}
finally
{
    Directory.Delete(root, recursive: true);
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
