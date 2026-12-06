using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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

var root = Path.Combine(Path.GetTempPath(), $"memeapp-recovery-rpc-{Guid.NewGuid():N}");
Directory.CreateDirectory(root);
try
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    names.AddIpAddress(IPAddress.Loopback);
    request.CertificateExtensions.Add(names.Build());
    using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
    using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
    builder.Logging.ClearProviders();
    builder.Services.AddDataProtection();
    builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
    builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(root, "accounts.sqlite")};Pooling=False"));
    builder.Services.AddMemeAccounts();
    var mailbox = new Mailbox();
    builder.Services.AddSingleton<IAccountMailSender>(mailbox);
    builder.Services.AddSingleton<LocalSessions>();
    builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(root, "library.sqlite")));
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
        await using var client = PinnedFusionClient.Create(new Uri(app.Urls.Single()), SHA256.HashData(certificate.RawData));
        var api = client.GetRequiredService<ILocalLibraryApi>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        const string password = "Pass123456!x";
        Check(await api.Register("alice", "alice@example.test", password, ct), "register");
        Check(await api.Confirm(mailbox.UserId!, mailbox.Token!, ct), "confirm");
        var token = await api.Login("alice", password, ct) ?? throw new Exception("login");
        var valid = new byte[200_000];
        new Random(42).NextBytes(valid);
        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(valid, 0);
        var mediaId = await new MediaTransfer(api, Path.Combine(root, "publisher"), 1_000_000)
            .Upload(token, Guid.NewGuid(), new MemoryStream(valid), ct);
        var item = Guid.NewGuid();
        await api.CreateWithMedia(token, Guid.NewGuid(), item, ["server"], mediaId, "image/png", "test.png", ct);

        var clientDir = Path.Combine(root, "client-media");
        var store = new MediaStore(clientDir);
        var offlineBytes = "offline-only original"u8.ToArray();
        var offlineId = await store.Put(new MemoryStream(offlineBytes), 1_000_000, ct);
        using var replica = new ReplicaStore(Path.Combine(root, "replica.sqlite"), "alice");
        var offlineItem = Guid.NewGuid();
        await replica.CreateLocal(offlineItem, ["offline"], offlineId, "image/png", "offline.png", store, ct);
        var corrupt = "damaged client original"u8.ToArray();
        var destination = Path.Combine(clientDir, mediaId);
        await File.WriteAllBytesAsync(destination, corrupt, ct);

        var proxy = DispatchProxy.Create<ILocalLibraryApi, FaultProxy>();
        var fault = (FaultProxy)proxy;
        fault.Inner = api;
        fault.Mode = FaultMode.Mismatch;
        await ExpectFailure<InvalidDataException>(() => new ReplicaDownload(proxy, replica, clientDir, 1_000_000).Pull(token, ct));
        await AssertPreserved();
        fault.Mode = FaultMode.Network;
        await ExpectFailure<IOException>(() => new ReplicaDownload(proxy, replica, clientDir, 1_000_000).Pull(token, ct));
        await AssertPreserved();

        await new ReplicaDownload(api, replica, clientDir, 1_000_000).Pull(token, ct);
        Check((await File.ReadAllBytesAsync(destination, ct)).SequenceEqual(valid), "server bytes not recovered");
        var backups = Directory.GetFiles(clientDir, $".quarantine-{mediaId}-*");
        Check(backups.Length == 1 && (await File.ReadAllBytesAsync(backups[0], ct)).SequenceEqual(corrupt), "original not quarantined");
        Check(replica.ReadMedia(item)?.MediaId == mediaId, "server metadata not installed");
        await AssertOffline();
        Console.WriteLine("PASS: loopback Fusion RPC media recovery, failed transfers and offline preservation");

        async Task AssertOffline()
        {
            Check((await File.ReadAllBytesAsync(Path.Combine(clientDir, offlineId), ct)).SequenceEqual(offlineBytes), "offline bytes changed");
            Check(replica.ReadMedia(offlineItem)?.MediaId == offlineId && replica.NewItems().Any(x => x.ItemId == offlineItem), "offline item changed");
        }
        async Task AssertPreserved()
        {
            Check((await File.ReadAllBytesAsync(destination, ct)).SequenceEqual(corrupt), "failed transfer changed original");
            Check(Directory.GetFiles(clientDir, $".quarantine-{mediaId}-*").Length == 0, "failed transfer quarantined original");
            Check(Directory.GetFiles(clientDir, ".download-*").Length == 0, "failed transfer left staging file");
            Check(replica.ReadMedia(item) is null, "failed transfer installed snapshot");
            await AssertOffline();
        }
    }
    finally { await app.StopAsync(); }
}
finally { Directory.Delete(root, recursive: true); }

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
static async Task ExpectFailure<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

public enum FaultMode { Mismatch, Network }
public class FaultProxy : DispatchProxy
{
    public required ILocalLibraryApi Inner { get; set; }
    public FaultMode Mode { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(ILocalLibraryApi.ReadMedia))
            return Read((string)args![0]!, (string)args[1]!, (long)args[2]!, (int)args[3]!, (CancellationToken)args[4]!);
        return method.Invoke(Inner, args);
    }
    private async Task<byte[]> Read(string token, string id, long offset, int count, CancellationToken ct)
    {
        // Fail after one real RPC chunk, so the client has a partially staged download.
        if (Mode == FaultMode.Network && offset > 0) throw new IOException("Injected network interruption");
        var bytes = await Inner.ReadMedia(token, id, offset, count, ct);
        if (Mode == FaultMode.Mismatch && offset == 0 && bytes.Length > 0) bytes[0] ^= 0x80;
        return bytes;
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
