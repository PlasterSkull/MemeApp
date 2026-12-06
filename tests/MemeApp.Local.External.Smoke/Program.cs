using System.Text.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using ActualLab.Fusion;
using ActualLab.Rpc;
using MemeApp.Local.Contracts;
using MemeApp.Sync.Client;
using Microsoft.Extensions.DependencyInjection;

if (args.Length == 1 && args[0] == "--observe-test-tls")
{
    // Test harness only: caller verifies that our own isolated process owns this loopback port.
    // This is not a trusted way to provision a pin for an application.
    using var tcp = new TcpClient();
    await tcp.ConnectAsync("127.0.0.1", 35545);
    using var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
    await tls.AuthenticateAsClientAsync("127.0.0.1");
    var certificate = tls.RemoteCertificate ?? throw new Exception("Test certificate missing");
    Console.WriteLine(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())));
    return;
}
if (args.Length == 0)
    throw new ArgumentException("Supply the dedicated disposable server test directory or a UI test mode.");
var tlsUi = args.Length == 2 && args[0] is ("--tls-verify-ui" or "--tls-change-ui" or "--tls-verify-media-ui");
var useTls = tlsUi || (args.Length == 3 && args[0] == "--tls" && Path.IsPathFullyQualified(args[2]));
var mode = tlsUi ? args[0].Replace("--tls-", "--", StringComparison.Ordinal) : args[0];
if (!useTls && (args.Length != 1 || (mode is not ("--verify-ui" or "--change-ui" or "--verify-media-ui") && !Path.IsPathFullyQualified(mode))))
    throw new ArgumentException("Supply the dedicated disposable server test directory or a UI test mode.");
ServiceProvider provider;
if (useTls)
    provider = PinnedFusionClient.Create(new Uri("https://127.0.0.1:35545/"), Convert.FromHexString(args[1]));
else
{
    var services = new ServiceCollection();
    services.AddLogging();
    var fusion = services.AddFusion();
    fusion.Rpc.AddWebSocketClient("http://127.0.0.1:35544/");
    fusion.AddClient<ILocalLibraryApi>();
    services.AddLocalRpcFormats();
    provider = services.BuildServiceProvider();
}
await using var ownedProvider = provider;
var api = provider.GetRequiredService<ILocalLibraryApi>();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var ct = timeout.Token;
if (mode is "--verify-ui" or "--change-ui" or "--verify-media-ui")
{
    var session = await api.Login("testworker", "Pass123456!x", ct) ?? throw new Exception("Test UI account login failed");
    using var list = JsonDocument.Parse(await api.List(session, ct));
    var entries = list.RootElement.EnumerateArray().ToArray();
    if (mode == "--verify-media-ui")
    {
        var types = entries.Select(x => x.GetProperty("Media").GetProperty("ContentType").GetString()).ToArray();
        if (entries.Length != 3 || !types.Contains("image/gif") || !types.Contains("video/mp4"))
            throw new Exception("Test GIF or video metadata missing");
        var video = entries.Single(x => x.GetProperty("Media").GetProperty("ContentType").GetString() == "video/mp4");
        if (!video.GetProperty("Tags").EnumerateArray().Any(x => x.GetString() == "during-upload"))
            throw new Exception("Edit made during media upload was not synchronized");
        foreach (var entry in entries)
        {
            var id = entry.GetProperty("Media").GetProperty("MediaId").GetString()!;
            if ((await api.ReadMedia(session, id, 0, 1000, ct)).Length == 0)
                throw new Exception("Test media missing");
        }
        Console.WriteLine("PASS: UI GIF and video uploaded");
        return;
    }
    if (mode == "--change-ui")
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
    if (entries.Length != 1 || !entries[0].GetProperty("Tags").EnumerateArray().Any(x => x.GetString() == "offline-tag")
        || !entries[0].GetProperty("Tags").EnumerateArray().Any(x => x.GetString() == "after-conflict"))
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
var root = useTls ? args[2] : args[0];
foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "mailbox"), "*.json"))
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
