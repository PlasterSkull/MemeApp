using System.Security.Cryptography;
using System.Text.Json;
using System.Reflection;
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

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}

var directory = Path.Combine(Path.GetTempPath(), $"memeapp-disconnect-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
try
{
    var mailbox = new Mailbox();
    var protection = new EphemeralDataProtectionProvider();
    var localPath = Path.Combine(directory, "replica.sqlite");
    var localMedia = Path.Combine(directory, "client-media");
    var secondPath = Path.Combine(directory, "replica-b.sqlite");
    var secondMedia = Path.Combine(directory, "client-b-media");
    var item = Guid.NewGuid();
    var rename = Guid.NewGuid();
    var addedOffline = Guid.NewGuid();
    var incomplete = Guid.NewGuid();
    var bytes = RandomNumberGenerator.GetBytes(200_000);
    "GIF89a"u8.CopyTo(bytes); // Signature only; this fixture is not a decodable GIF.
    string mediaId;
    string firstToken;
    const string password = "Pass123456!x";
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    var ct = deadline.Token;
    await using (var host = await Harness.Start(directory, mailbox, protection))
    await using (var client = Harness.Client(host.Urls.Single()))
    {
        var api = client.GetRequiredService<ILocalLibraryApi>();
        Check(await api.Register("alice", "alice@example.test", password, ct), "Registration failed");
        Check(await api.Confirm(mailbox.UserId!, mailbox.Token!, ct), "Confirmation failed");
        var token = await api.Login("alice", password, ct) ?? throw new Exception("Login failed");
        firstToken = token;
        var upload = Guid.NewGuid();
        mediaId = await new MediaTransfer(api, localMedia, 1_000_000).Upload(token, upload, new MemoryStream(bytes), ct);
        await api.Create(token, Guid.NewGuid(), item, ["before"], ct);
        await api.AttachMedia(token, Guid.NewGuid(), item, mediaId, "image/gif", "sample.gif", ct);
        await api.Create(token, Guid.NewGuid(), rename, ["old"], ct);
        await api.AttachMedia(token, Guid.NewGuid(), rename, mediaId, "image/gif", "rename.gif", ct);
        await api.Create(token, Guid.NewGuid(), incomplete, ["metadata-only"], ct);
        using var replica = new ReplicaStore(localPath, "server/alice");
        await new ReplicaDownload(api, replica, localMedia, 1_000_000).Pull(token, ct);
        Check(replica.ReadMedia(item)?.MediaId == mediaId && replica.Read(incomplete) is null,
            "Metadata-only item blocked or entered initial replica");
        await api.AttachMedia(token, Guid.NewGuid(), incomplete, mediaId, "image/gif", "attached.gif", ct);
        await new ReplicaDownload(api, replica, localMedia, 1_000_000).Pull(token, ct);
        Check(replica.ReadMedia(incomplete)?.MediaId == mediaId, "Attached item did not enter replica");
        using var second = new ReplicaStore(secondPath, "server/alice");
        await new ReplicaDownload(api, second, secondMedia, 1_000_000).Pull(token, ct);
    }

    // The test server and both of its RPC transport and client have actually stopped here.
    using (var replica = new ReplicaStore(localPath, "server/alice"))
    {
        replica.Edit(item, ["before", "offline-a"]);
        replica.Edit(rename, ["rename-a"]);
        await replica.CreateLocal(addedOffline, ["new-offline"], mediaId, "image/gif", "new.gif", new MediaStore(localMedia));
        Check(replica.Read(item)!.DesiredTags.Contains("offline-a") && replica.NewItems().Length == 1, "Offline operations failed");
    }
    using (var second = new ReplicaStore(secondPath, "server/alice"))
    {
        second.Edit(item, ["before", "offline-b"]);
        second.Edit(rename, ["rename-b"]);
    }
    await new MediaStore(localMedia).Verify(mediaId);

    await using (var host = await Harness.Start(directory, mailbox, protection))
    await using (var client = Harness.Client(host.Urls.Single()))
    {
        var api = client.GetRequiredService<ILocalLibraryApi>();
        var token = firstToken;
        using var replica = new ReplicaStore(localPath, "server/alice");
        Check(await new ReplicaSynchronizer(api, replica, localMedia, 1_000_000).Synchronize(token, ct), "Synchronization conflicted");
        using var second = new ReplicaStore(secondPath, "server/alice");
        var syncSecond = new ReplicaSynchronizer(api, second, secondMedia, 1_000_000);
        Check(!await syncSecond.Synchronize(token, ct), "Concurrent rename did not conflict");
        var conflict = second.Conflicts().Single(x => !x.Resolved);
        Check(conflict.Local.SequenceEqual(["rename-b"]) && conflict.Remote.SequenceEqual(["rename-a"]), "Conflict versions lost");
        second.Resolve(conflict.OperationId, ["chosen"]);
        Check(await syncSecond.Synchronize(token, ct), "Conflict resolution failed");
        var itemJson = await api.Read(token, item, ct);
        Check(itemJson?.Contains("offline-a") == true && itemJson.Contains("offline-b"), "Independent offline edits not merged");
        Check((await api.Read(token, addedOffline, ct))?.Contains("new-offline") == true, "Offline creation not uploaded");
        Check(JsonDocument.Parse(await api.List(token, ct)).RootElement.GetArrayLength() == 4, "Library count incorrect");
        Check(replica.NewItems().Length == 0 && replica.ReadMedia(addedOffline)?.MediaId == mediaId, "Replica publication not recorded");
        var extra = new List<Guid>();
        for (var i = 0; i < 25; i++)
        {
            var id = Guid.NewGuid();
            extra.Add(id);
            await api.Create(token, Guid.NewGuid(), id, ["paged"], ct);
            await api.AttachMedia(token, Guid.NewGuid(), id, mediaId, "image/gif", "paged.gif", ct);
        }
        await new ReplicaDownload(api, replica, localMedia, 1_000_000).Pull(token, ct);
        Check(extra.All(id => replica.ReadMedia(id)?.MediaId == mediaId), "Paged library download incomplete");
        var stagedId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var laterId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        object Entry(Guid id) => new { ItemId = id, Revision = 1, Tags = new[] { "staged" },
            Media = new { MediaId = mediaId, ContentType = "image/gif", Name = "paged.gif" } };
        string Page(long version, bool more, string next, params object[] entries)
            => JsonSerializer.Serialize(new { Version = version, HasMore = more, Next = next, Entries = entries });
        var fake = DispatchProxy.Create<ILocalLibraryApi, PageProxy>();
        ((PageProxy)(object)fake).List = (after, limit) => after == ""
            ? Page(1, true, stagedId.ToString("D"), Entry(stagedId))
            : Page(2, false, laterId.ToString("D"), Entry(laterId));
        try { await new ReplicaDownload(fake, replica, localMedia, 1_000_000).Pull(token, ct); throw new Exception("Changing scan succeeded"); }
        catch (InvalidOperationException) { }
        Check(replica.Read(stagedId) is null && replica.Read(laterId) is null, "Invalidated scan modified replica");
        ((PageProxy)(object)fake).List = (after, limit) => Page(1, false, stagedId.ToString("D"), Entry(laterId), Entry(stagedId));
        try { await new ReplicaDownload(fake, replica, localMedia, 1_000_000).Pull(token, ct); throw new Exception("Unordered scan succeeded"); }
        catch (InvalidDataException) { }
        Check(replica.Read(stagedId) is null && replica.Read(laterId) is null, "Unordered scan modified replica");
        replica.Edit(item, ["offline-preserved"]);
        var pending = replica.Prepare(item)!;
        try
        {
            replica.InstallSnapshot([
                (stagedId, 1, ["staged"], new(stagedId, mediaId, "image/gif", "paged.gif")),
                (item, replica.Read(item)!.ServerRevision + 1, ["remote"], new(item, mediaId, "image/gif", "sample.gif"))
            ]);
            throw new Exception("Dirty snapshot succeeded");
        }
        catch (InvalidOperationException) { }
        Check(replica.Read(stagedId) is null && replica.Prepare(item)!.Id == pending.Id
            && replica.Read(item)!.DesiredTags.Contains("offline-preserved"), "Snapshot rollback lost offline changes");
        await api.RequestPasswordReset("alice@example.test", ct);
        Check(await api.ResetPassword(mailbox.UserId!, mailbox.Token!, "NewPass12345!x", ct), "Password reset failed");
        var revoked = false;
        try { await api.Read(token, item, ct); }
        catch (UnauthorizedAccessException) { revoked = true; }
        Check(revoked, "Persisted session survived password reset");
    }
    Console.WriteLine("PASS: real loopback server stop/restart, offline edit/add, Fusion sync and media retention");
}
finally
{
    Directory.Delete(directory, recursive: true);
}

public class PageProxy : DispatchProxy
{
    public Func<string, int, string> List { get; set; } = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
        => method?.Name == nameof(ILocalLibraryApi.ListPage)
            ? Task.FromResult(List((string)args![1]!, (int)args[2]!))
            : throw new NotSupportedException();
}

static class Harness
{
    public static async Task<WebApplication> Start(string directory, Mailbox mailbox, IDataProtectionProvider protection)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection();
        builder.Services.AddSingleton(protection);
        builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(directory, "accounts.sqlite")};Pooling=False"));
        builder.Services.AddMemeAccounts();
        builder.Services.AddSingleton<IAccountMailSender>(mailbox);
        builder.Services.AddSingleton(_ => new LocalSessions(Path.Combine(directory, "sessions.sqlite")));
        builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(directory, "server-library.sqlite")));
        builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(directory, "server-media"), 1_000_000));
        var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
        fusion.AddWebServer();
        fusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
        builder.Services.AddLocalRpcFormats();
        var app = builder.Build();
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
        app.UseWebSockets();
        app.UseBoundedWebSockets(512 * 1024);
        app.MapRpcWebSocketServer();
        await app.StartAsync();
        return app;
    }

    public static ServiceProvider Client(string address)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var fusion = services.AddFusion();
        fusion.Rpc.AddWebSocketClient(address);
        fusion.AddClient<ILocalLibraryApi>();
        services.AddLocalRpcFormats();
#pragma warning disable ASP0000 // The test client is intentionally separate from the server DI container.
        return services.BuildServiceProvider();
#pragma warning restore ASP0000
    }
}

sealed class Mailbox : IAccountMailSender
{
    public string? UserId { get; private set; }
    public string? Token { get; private set; }
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    {
        UserId = userId;
        Token = token;
        return Task.CompletedTask;
    }
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}
