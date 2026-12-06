using ActualLab.Fusion;
using ActualLab.Rpc;
using MemeApp.Demo.Contracts;
using MemeApp.Demo.Server;
using Microsoft.Extensions.DependencyInjection;

if (args.Contains("--storage"))
{
    var directory = Path.Combine(Path.GetTempPath(), $"memeapp-test-{Guid.NewGuid():N}");
    try
    {
        using (var store = new DemoFileStore(directory))
        {
            var localLibrary = new DemoLibrary(new ServiceCollection().AddSingleton(store).BuildServiceProvider());
            await localLibrary.Add("test.png", "image/png", "eA==", "one,two");
            try
            {
                using var second = new DemoFileStore(directory);
                throw new Exception("Concurrent store unexpectedly opened");
            }
            catch (IOException)
            {
                Console.WriteLine("PASS: concurrent store rejected");
            }
        }
        using (var store = new DemoFileStore(directory))
        {
            var localLibrary = new DemoLibrary(new ServiceCollection().AddSingleton(store).BuildServiceProvider());
            var entries = await localLibrary.List();
            if (entries.Length != 1 || !entries[0].Contains("test.png") || !entries[0].Contains("one,two"))
                throw new Exception("Persistent round trip failed");
            var hash = EntryHash.Compute(entries[0]);
            if (!await localLibrary.UpdateTags(0, hash, "three,four"))
                throw new Exception("Tag update failed");
            if (await localLibrary.UpdateTags(0, hash, "stale")
                || await localLibrary.UpdateTags(-1, hash, "invalid"))
                throw new Exception("Stale or invalid update accepted");
            try
            {
                await localLibrary.UpdateTags(0, EntryHash.Compute((await localLibrary.List())[0]), new string('x', 501));
                throw new Exception("Oversized tags accepted");
            }
            catch (ArgumentException) { }
            try
            {
                await localLibrary.Add("invalid.svg", "image/svg+xml", "eA==", "");
                throw new Exception("Invalid media unexpectedly accepted");
            }
            catch (ArgumentException) { }
            if ((await localLibrary.List()).Length != 1)
                throw new Exception("Invalid media changed stored data");
        }
        using (var store = new DemoFileStore(directory))
        {
            var entry = (await new DemoLibrary(new ServiceCollection().AddSingleton(store).BuildServiceProvider()).List()).Single();
            if (!entry.Contains("three,four") || entry.Contains("stale"))
                throw new Exception("Updated tags not persisted");
        }
        File.WriteAllText(Path.Combine(directory, "demo-library.json"), "{bad json");
        try
        {
            using var store = new DemoFileStore(directory);
            _ = new DemoLibrary(new ServiceCollection().AddSingleton(store).BuildServiceProvider());
            throw new Exception("Corrupt data unexpectedly accepted");
        }
        catch (System.Text.Json.JsonException) { }
        if (File.ReadAllText(Path.Combine(directory, "demo-library.json")) != "{bad json")
            throw new Exception("Corrupt data was overwritten");
        Console.WriteLine("PASS: persistence, validation and corruption handling");
    }
    finally
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
    return;
}

var services = new ServiceCollection();
services.AddLogging();
var fusion = services.AddFusion();
fusion.Rpc.AddWebSocketClient("http://127.0.0.1:35543/");
fusion.AddClient<IDemoLibrary>();
await using var provider = services.BuildServiceProvider();
var library = provider.GetRequiredService<IDemoLibrary>();
if (!TagSearch.Matches("кот, смешное", "КОТ, смешное")
    || TagSearch.Matches("кот", "кот, смешное")
    || !TagSearch.Matches("кот", ""))
    throw new Exception("Tag AND filtering failed");
Console.WriteLine("PASS: case-insensitive AND tag matching");
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var before = await library.List(timeout.Token);
await library.Add("smoke.png", "image/png",
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l2kAAAAASUVORK5CYII=",
    "one,two", timeout.Token);
// Wait for invalidation to propagate, rather than assuming RPC ordering.
var deadline = DateTime.UtcNow.AddSeconds(5);
while (DateTime.UtcNow < deadline)
{
    await Task.Delay(100, timeout.Token);
    var after = await library.List(timeout.Token);
    if (after.Length == before.Length + 1 && after.Any(x => x.Contains("smoke.png")))
    {
        Console.WriteLine("PASS: Fusion RPC add/list and invalidation");
        var index = Array.FindIndex(after, x => x.Contains("smoke.png"));
        var originalHash = EntryHash.Compute(after[index]);
        if (!await library.UpdateTags(index, originalHash, "edited,tag", timeout.Token))
            throw new Exception("RPC update failed");
        if (await library.UpdateTags(index, originalHash, "stale", timeout.Token))
            throw new Exception("RPC stale update accepted");
        var editDeadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < editDeadline)
        {
            await Task.Delay(100, timeout.Token);
            if ((await library.List(timeout.Token))[index].Contains("edited,tag"))
                break;
        }
        if (!(await library.List(timeout.Token))[index].Contains("edited,tag"))
            throw new Exception("Tag update invalidation failed");
        Console.WriteLine("PASS: RPC tag edit, conflict and invalidation");
        try
        {
            await library.Add("bad.svg", "image/svg+xml", "eA==", "", timeout.Token);
            throw new Exception("Unsupported media was accepted");
        }
        catch (Exception error) when (error.Message != "Unsupported media was accepted")
        {
            Console.WriteLine("PASS: unsupported media rejected");
        }
        await library.Add("limit.png", "image/png", Convert.ToBase64String(new byte[2_000_000]), "", timeout.Token);
        Console.WriteLine("PASS: 2 MB payload over Fusion RPC");
        await library.Add("clip.mp4", "video/mp4", Convert.ToBase64String(new byte[100]), "video", timeout.Token);
        Console.WriteLine("PASS: video/mp4 accepted over Fusion RPC (bytes are not a playable video)");
        return;
    }
}
throw new Exception("Fusion list was not invalidated after add");
