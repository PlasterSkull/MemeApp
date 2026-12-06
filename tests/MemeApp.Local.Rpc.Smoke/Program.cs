using System.Collections.Concurrent;
using System.Text.Json;
using ActualLab.Fusion;
using ActualLab.Fusion.Server;
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using MemeApp.Accounts;
using MemeApp.Library.Server;
using MemeApp.Local.Contracts;
using MemeApp.Local.Services;
using MemeApp.Sync;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

static void Check(bool value, string message)
{
    if (!value)
        throw new Exception(message);
}
static async Task ExpectDenied<T>(Func<Task> action) where T : Exception
{
    var denied = false;
    try { await action(); }
    catch (T) { denied = true; }
    Check(denied, "Unauthorized request unexpectedly succeeded");
}
static async Task Push(ILocalLibraryApi api, string token, OfflineOutbox outbox, CancellationToken ct)
{
    foreach (var operation in outbox.Pending())
    {
        var local = JsonSerializer.Deserialize<string[]>(operation.LocalValue)!;
        var json = await api.UpdateTags(token, operation.Id, operation.ItemId, operation.BaseRevision, local, ct);
        var result = JsonSerializer.Deserialize<TagUpdateResult>(json)!;
        if (result.Status == "conflict")
            outbox.RecordConflict(operation.Id, result.Revision, JsonSerializer.Serialize(result.Remote));
        else if (result.Status == "applied")
            outbox.Acknowledge(operation.Id);
        else
            throw new InvalidOperationException("Unknown server result.");
    }
}

var directory = Path.Combine(Path.GetTempPath(), $"memeapp-rpc-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
try
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.ClearProviders(); // Never write test credentials or bearer tokens to logs.
    builder.Services.AddDataProtection();
    builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
    builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(directory, "accounts.sqlite")};Pooling=False"));
    builder.Services.AddMemeAccounts();
    builder.Services.AddSingleton<Mailbox>();
    builder.Services.AddSingleton<IAccountMailSender>(sp => sp.GetRequiredService<Mailbox>());
    builder.Services.AddSingleton<LocalSessions>();
    builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(directory, "library.sqlite")));
    var serverFusion = builder.Services.AddFusion(RpcServiceMode.Server);
    serverFusion.AddWebServer();
    serverFusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
    await using var app = builder.Build();
    await using (var scope = app.Services.CreateAsyncScope())
        await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
    app.UseWebSockets();
    app.MapRpcWebSocketServer();
    await app.StartAsync();
    try
    {
        ServiceProvider BuildClient()
        {
            var clientServices = new ServiceCollection();
            clientServices.AddLogging();
            var clientFusion = clientServices.AddFusion();
            clientFusion.Rpc.AddWebSocketClient(app.Urls.Single());
            clientFusion.AddClient<ILocalLibraryApi>();
#pragma warning disable ASP0000 // Independent test clients must not share the server's service provider.
            return clientServices.BuildServiceProvider();
#pragma warning restore ASP0000
        }
        await using var clientProvider = BuildClient();
        await using var bobProvider = BuildClient();
        var api = clientProvider.GetRequiredService<ILocalLibraryApi>();
        var bobApi = bobProvider.GetRequiredService<ILocalLibraryApi>();
        var mailbox = app.Services.GetRequiredService<Mailbox>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        const string password = "Pass123456!x";
        Check(await api.Register("alice", "alice@example.test", password, ct), "Alice registration failed");
        Check(await api.Login("alice", password, ct) is null, "Unconfirmed login succeeded");
        var aliceMail = mailbox.Get("alice@example.test");
        Check(await api.Confirm(aliceMail.UserId, aliceMail.Token, ct), "Alice confirmation failed");
        var alice = await api.Login("ALICE", password, ct) ?? throw new Exception("Alice login failed");
        Check(await bobApi.Register("bob", "bob@example.test", password, ct), "Bob registration failed");
        var bobMail = mailbox.Get("bob@example.test");
        Check(await bobApi.Confirm(bobMail.UserId, bobMail.Token, ct), "Bob confirmation failed");
        var bob = await bobApi.Login("bob@example.test", password, ct) ?? throw new Exception("Bob login failed");
        var item = Guid.NewGuid();
        await api.Create(alice, Guid.NewGuid(), item, ["private"], ct);
        Check((await api.Read(alice, item, ct))?.Contains("private") == true, "Owner cannot read item");
        Check(await bobApi.Read(bob, item, ct) is null, "Another owner read item");
        await ExpectDenied<KeyNotFoundException>(() => bobApi.UpdateTags(bob, Guid.NewGuid(), item, 1, ["stolen"], ct));
        await ExpectDenied<UnauthorizedAccessException>(() => api.Read(new string('A', 64), item, ct));
        var opA = await api.UpdateTags(alice, Guid.NewGuid(), item, 1, ["private", "a"], ct);
        var opB = await api.UpdateTags(alice, Guid.NewGuid(), item, 1, ["private", "b"], ct);
        Check(JsonDocument.Parse(opA).RootElement.GetProperty("Status").GetString() == "applied"
            && JsonDocument.Parse(opB).RootElement.GetProperty("Value").GetArrayLength() == 3, "RPC merge failed");
        var otherAlice = await bobApi.Login("alice", password, ct) ?? throw new Exception("Second device login failed");
        var rename = Guid.NewGuid();
        await api.Create(alice, Guid.NewGuid(), rename, ["old"], ct);
        using (var a = new OfflineOutbox(Path.Combine(directory, "device-a.sqlite"), "test/alice"))
        using (var b = new OfflineOutbox(Path.Combine(directory, "device-b.sqlite"), "test/alice"))
        {
            var aOperation = new OfflineOperation(Guid.NewGuid(), rename, 1, "[\"old\"]", "[\"rename-a\"]");
            a.Enqueue(aOperation);
            b.Enqueue(new(Guid.NewGuid(), rename, 1, "[\"old\"]", "[\"rename-b\"]"));
            // Deliberately discard the first RPC reply before retrying its queued id.
            await api.UpdateTags(alice, aOperation.Id, rename, 1, ["rename-a"], ct);
            await Push(api, alice, a, ct);
            await Push(bobApi, otherAlice, b, ct);
            var conflict = b.Conflicts().Single();
            Check(JsonSerializer.Deserialize<string[]>(conflict.LocalValue)!.SequenceEqual(["rename-b"])
                && JsonSerializer.Deserialize<string[]>(conflict.RemoteValue)!.SequenceEqual(["rename-a"]), "RPC conflict lost a version");
            b.Resolve(conflict.OperationId, Guid.NewGuid(), "[\"chosen\"]");
            await Push(bobApi, otherAlice, b, ct);
            Check((await api.Read(alice, rename, ct))?.Contains("chosen") == true, "RPC resolution not applied");
        }
        await api.RequestPasswordReset("alice@example.test", ct);
        var reset = mailbox.Get("alice@example.test");
        Check(await api.ResetPassword(reset.UserId, reset.Token, "NewPass12345!x", ct), "Reset failed");
        await ExpectDenied<UnauthorizedAccessException>(() => api.Read(alice, item, ct));
        await ExpectDenied<UnauthorizedAccessException>(() => bobApi.Read(otherAlice, item, ct));
        var newAlice = await api.Login("alice@example.test", "NewPass12345!x", ct) ?? throw new Exception("Login after reset failed");
        Check(await api.Read(newAlice, item, ct) is not null, "New session lost owner");
        await api.Logout(newAlice, ct);
        await ExpectDenied<UnauthorizedAccessException>(() => api.Read(newAlice, item, ct));
        Console.WriteLine("PASS: loopback Fusion RPC identity, owner isolation, tag merge, reset and session revocation");
    }
    finally
    {
        await app.StopAsync();
    }
}
finally
{
    Directory.Delete(directory, recursive: true);
}

sealed class Mailbox : IAccountMailSender
{
    private readonly ConcurrentDictionary<string, (string UserId, string Token)> _messages = new(StringComparer.OrdinalIgnoreCase);
    public (string UserId, string Token) Get(string address) => _messages[address];
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    {
        _messages[address] = (userId, token);
        return Task.CompletedTask;
    }
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}
