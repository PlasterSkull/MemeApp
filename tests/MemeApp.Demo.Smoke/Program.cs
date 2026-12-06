using ActualLab.Fusion;
using ActualLab.Rpc;
using MemeApp.Demo.Contracts;
using Microsoft.Extensions.DependencyInjection;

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
        return;
    }
}
throw new Exception("Fusion list was not invalidated after add");
