using System.Text.Json;
using ActualLab.Fusion;
using ActualLab.Rpc;
using MemeApp.Local.Contracts;
using Microsoft.Extensions.DependencyInjection;

if (args.Length != 1 || (args[0] is not ("--verify-ui" or "--change-ui") && !Path.IsPathFullyQualified(args[0])))
    throw new ArgumentException("Supply the dedicated disposable server test directory or a UI test mode.");
var services = new ServiceCollection();
services.AddLogging();
var fusion = services.AddFusion();
fusion.Rpc.AddWebSocketClient("http://127.0.0.1:35544/");
fusion.AddClient<ILocalLibraryApi>();
await using var provider = services.BuildServiceProvider();
var api = provider.GetRequiredService<ILocalLibraryApi>();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var ct = timeout.Token;
if (args[0] is "--verify-ui" or "--change-ui")
{
    var session = await api.Login("testworker", "Pass123456!x", ct) ?? throw new Exception("Test UI account login failed");
    using var list = JsonDocument.Parse(await api.List(session, ct));
    var entries = list.RootElement.EnumerateArray().ToArray();
    if (args[0] == "--change-ui")
    {
        if (entries.Length != 1)
            throw new Exception("Unexpected UI test library");
        var existingItem = entries[0].GetProperty("ItemId").GetGuid();
        var revision = entries[0].GetProperty("Revision").GetInt64();
        var response = await api.UpdateTags(session, Guid.NewGuid(), existingItem, revision, ["remote-tag"], ct);
        using var result = JsonDocument.Parse(response);
        if (result.RootElement.GetProperty("Status").GetString() != "applied")
            throw new Exception("Concurrent UI test change failed");
        Console.WriteLine("PASS: concurrent server tag change");
        return;
    }
    if (entries.Length != 1 || !entries[0].GetProperty("Tags").EnumerateArray().Any(x => x.GetString() == "offline-tag"))
        throw new Exception("Offline UI edit was not received by the server");
    var media = entries[0].GetProperty("Media").GetProperty("MediaId").GetString()!;
    if ((await api.ReadMedia(session, media, 0, 1000, ct)).Length == 0)
        throw new Exception("UI media was not received by the server");
    Console.WriteLine("PASS: server contains offline UI edit and media");
    return;
}
var email = $"{Guid.NewGuid():N}@example.test";
var username = "user" + Guid.NewGuid().ToString("N");
const string password = "Pass123456!x";
if (!await api.Register(username, email, password, ct))
    throw new Exception("Test registration failed");
string? userId = null, code = null;
foreach (var path in Directory.EnumerateFiles(Path.Combine(args[0], "mailbox"), "*.json"))
{
    using var message = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
    if (message.RootElement.GetProperty("address").GetString() != email)
        continue;
    userId = message.RootElement.GetProperty("userId").GetString();
    code = message.RootElement.GetProperty("token").GetString();
    break;
}
if (userId is null || code is null || !await api.Confirm(userId, code, ct))
    throw new Exception("Test confirmation failed");
var token = await api.Login(username, password, ct) ?? throw new Exception("Test login failed");
var item = Guid.NewGuid();
await api.Create(token, Guid.NewGuid(), item, ["external-test"], ct);
if ((await api.Read(token, item, ct))?.Contains("external-test") != true)
    throw new Exception("Test item missing");
await api.Logout(token, ct);
Console.WriteLine("PASS: standalone test host, mailbox, confirmation and Fusion RPC");
