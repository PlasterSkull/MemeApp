using System.Reflection;
using System.Text.Json.Nodes;
using ActualLab.Fusion;
using ActualLab.Fusion.Server;
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using MemeApp.Accounts;
using MemeApp.Library.Server;
using MemeApp.Local.Contracts;
using MemeApp.Local.Services;
using MemeApp.Sync;
using MemeApp.Sync.Client;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// All state is synthetic; the only listener binds to loopback on an ephemeral port.
var root = Path.Combine(Path.GetTempPath(), "memeapp-v2-rpc-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddDataProtection();
builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(root, "accounts.db")};Pooling=False"));
builder.Services.AddMemeAccounts();
var mailbox = new Mailbox();
builder.Services.AddSingleton<IAccountMailSender>(mailbox);
builder.Services.AddSingleton<LocalSessions>();
builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(root, "server.db")));
builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(root, "server-media"), 1_000_000));
var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
fusion.AddWebServer();
fusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
builder.Services.AddLocalRpcFormats();
await using var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
app.UseWebSockets();
app.UseBoundedWebSockets(512 * 1024);
app.MapRpcWebSocketServer();
await app.StartAsync();
try
{
    var services = new ServiceCollection();
    services.AddLogging();
    var clientFusion = services.AddFusion();
    clientFusion.Rpc.AddWebSocketClient(app.Urls.Single());
    clientFusion.AddClient<ILocalLibraryApi>();
    services.AddLocalRpcFormats();
#pragma warning disable ASP0000
    await using var client = services.BuildServiceProvider();
#pragma warning restore ASP0000
    var api = client.GetRequiredService<ILocalLibraryApi>();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    var ct = timeout.Token;
    const string password = "Pass123456!x";
    async Task<(string Token, string Owner)> Register(string name)
    {
        Check(await api.Register(name, name + "@example.test", password, ct), "register");
        var id = mailbox.UserId!;
        Check(await api.Confirm(id, mailbox.Token!, ct), "confirm");
        return (await api.Login(name, password, ct) ?? throw new Exception("login"), id);
    }
    var alice = await Register("alice");
    var bob = await Register("bob");
    var server = app.Services.GetRequiredService<LibraryStore>();
    var ids = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToArray();
    foreach (var id in ids) server.Create(alice.Owner, Guid.NewGuid(), id, ["synthetic"]);
    var privateId = Guid.NewGuid();
    server.Create(bob.Owner, Guid.NewGuid(), privateId, ["private"]);
    var bytes = new byte[150_000];
    new Random(42).NextBytes(bytes);
    new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(bytes, 0);
    var mediaId = await new MediaTransfer(api, Path.Combine(root, "publisher"), 1_000_000)
        .Upload(alice.Token, Guid.NewGuid(), new MemoryStream(bytes), ct);
    var mediaItem = Guid.NewGuid();
    await api.CreateWithMedia(alice.Token, Guid.NewGuid(), mediaItem, ["media"], mediaId, "image/png", "synthetic.png", ct);

    // V1 sees the same live synthetic set before a tombstone activates the server V1 gate.
    using (var v1 = new ReplicaStore(Path.Combine(root, "v1.db"), alice.Owner))
    {
        await new ReplicaDownload(api, v1, Path.Combine(root, "v1-media"), 1_000_000).Pull(alice.Token, ct);
        Check(v1.Read(mediaItem) is not null && v1.Read(privateId) is null && v1.InitialSnapshotComplete, "V1 comparison");
    }
    // Tombstone injected directly into the isolated store, never through an RPC endpoint.
    server.DeleteV2(alice.Owner, Guid.NewGuid(), ids[0], 1);
    var tombstones = await api.ListTombstonesV2(alice.Token, "", 20, ct);
    Check(tombstones.Contains(ids[0].ToString(), StringComparison.OrdinalIgnoreCase), "tombstone read RPC");
    Check(!(await api.ListTombstonesV2(bob.Token, "", 20, ct)).Contains(ids[0].ToString(), StringComparison.OrdinalIgnoreCase), "tombstone owner isolation");
    using (var bobReplica = new ReplicaStore(Path.Combine(root, "bob.db"), bob.Owner))
    {
        await new ReplicaDownloadV2(api, bobReplica, Path.Combine(root, "bob-media"), 1_000_000).Pull(bob.Token, ct);
        Check(bobReplica.List().Length == 1 && bobReplica.Read(privateId) is not null && bobReplica.Read(mediaItem) is null, "other owner snapshot isolation");
    }
    using var replica = new ReplicaStore(Path.Combine(root, "replica.db"), alice.Owner);
    var dir = Path.Combine(root, "client-media");
    Directory.CreateDirectory(dir);
    var damaged = "damaged synthetic original"u8.ToArray();
    await File.WriteAllBytesAsync(Path.Combine(dir, mediaId), damaged, ct);
    var proxy = DispatchProxy.Create<ILocalLibraryApi, FaultProxy>();
    var fault = (FaultProxy)proxy;
    fault.Inner = api;
    fault.Mode = "malformed";
    await Expect<InvalidDataException>(() => new ReplicaDownloadV2(proxy, replica, dir, 1_000_000).Pull(alice.Token, ct));
    Check(replica.List().Length == 0, "malformed page installed");
    fault.Mode = "corrupt";
    await Expect<InvalidDataException>(() => new ReplicaDownloadV2(proxy, replica, dir, 1_000_000).Pull(alice.Token, ct));
    Check(replica.List().Length == 0 && (await File.ReadAllBytesAsync(Path.Combine(dir, mediaId), ct)).SequenceEqual(damaged), "corruption installed or damaged cache");
    fault.Mode = "network";
    await Expect<IOException>(() => new ReplicaDownloadV2(proxy, replica, dir, 1_000_000).Pull(alice.Token, ct));
    Check(replica.List().Length == 0, "network failure installed");
    fault.Mode = "unstable";
    await Expect<InvalidOperationException>(() => new ReplicaDownloadV2(proxy, replica, dir, 1_000_000).Pull(alice.Token, ct));
    Check(replica.List().Length == 0, "unstable snapshot installed");
    fault.Mode = "cancel";
    using (var cancelled = new CancellationTokenSource())
    {
        fault.Cancel = cancelled;
        await Expect<OperationCanceledException>(() => new ReplicaDownloadV2(proxy, replica, dir, 1_000_000).Pull(alice.Token, cancelled.Token));
    }
    Check(replica.List().Length == 0, "cancelled snapshot installed");
    // Each failed transition must leave legacy mode usable.
    using (await replica.AcquireLegacySync(ct)) { }
    fault.Mode = "count";
    fault.Pages = 0;
    await new ReplicaDownloadV2(proxy, replica, dir, 1_000_000).Pull(alice.Token, ct);
    Check(fault.Pages >= 3, "multi-page scan and final version check");
    Check(replica.List().Length == 25 && replica.Read(privateId) is null, "owner isolation or live count");
    Check(replica.TombstoneRevisionV2(ids[0]) == 2, "tombstone installation");
    Check(replica.ReadMedia(mediaItem)?.MediaId == mediaId && (await File.ReadAllBytesAsync(Path.Combine(dir, mediaId), ct)).SequenceEqual(bytes), "media recovery");
    Check(Directory.GetFiles(dir, $".quarantine-{mediaId}-*").Length == 1, "corrupt original retained");
    await Expect<InvalidOperationException>(async () => { using var lease = await replica.AcquireLegacySync(ct); });
    Console.WriteLine($"PASS: isolated V2 loopback RPC; synthetic files retained at {root}");
}
finally { await app.StopAsync(); }

static void Check(bool value, string message) { if (!value) throw new Exception(message); }
static async Task Expect<T>(Func<Task> run) where T : Exception
{
    try { await run(); } catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}

public class FaultProxy : DispatchProxy
{
    public ILocalLibraryApi Inner { get; set; } = null!;
    public string Mode { get; set; } = "";
    public int Pages { get; set; }
    public CancellationTokenSource? Cancel { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(ILocalLibraryApi.ListPageV2))
            return Page((string)args![0]!, (string)args[1]!, (int)args[2]!, (CancellationToken)args[3]!);
        if (method.Name == nameof(ILocalLibraryApi.ReadMedia))
            return Media((string)args![0]!, (string)args[1]!, (long)args[2]!, (int)args[3]!, (CancellationToken)args[4]!);
        return method.Invoke(Inner, args);
    }
    private async Task<string> Page(string token, string after, int limit, CancellationToken ct)
    {
        var json = await Inner.ListPageV2(token, after, limit, ct);
        Pages++;
        if (Mode == "cancel" && limit == 1) Cancel!.Cancel();
        if (Mode == "malformed")
        {
            var node = JsonNode.Parse(json)!;
            node["Next"] = "invalid";
            return node.ToJsonString();
        }
        if (Mode == "unstable" && after != "")
        {
            var node = JsonNode.Parse(json)!;
            node["Version"] = node["Version"]!.GetValue<long>() + 1;
            return node.ToJsonString();
        }
        return json;
    }
    private async Task<byte[]> Media(string token, string id, long offset, int count, CancellationToken ct)
    {
        if (Mode == "network" && offset > 0) throw new IOException("injected interruption");
        var bytes = await Inner.ReadMedia(token, id, offset, count, ct);
        if (Mode == "corrupt" && offset == 0 && bytes.Length > 0) bytes[0] ^= 0x80;
        return bytes;
    }
}
sealed class Mailbox : IAccountMailSender
{
    public string? UserId { get; private set; }
    public string? Token { get; private set; }
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    { UserId = userId; Token = token; return Task.CompletedTask; }
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}
