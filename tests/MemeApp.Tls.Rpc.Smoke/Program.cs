using System.Net;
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
using MemeApp.Sync.Client;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var directory = Path.Combine(Path.GetTempPath(), $"memeapp-tls-{Guid.NewGuid():N}");
Directory.CreateDirectory(directory);
try
{
    using var key = RSA.Create(2048);
    var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    names.AddIpAddress(IPAddress.Loopback);
    request.CertificateExtensions.Add(names.Build());
    using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
    // Windows Schannel cannot serve a certificate backed by an ephemeral key handle.
    // DefaultKeySet imports only this disposable test key; the certificate is disposed after the test.
    using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
    var pin = SHA256.HashData(certificate.RawData);
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
    builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
    builder.Logging.ClearProviders();
    builder.Services.AddDataProtection();
    builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
    builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(directory, "accounts.sqlite")};Pooling=False"));
    builder.Services.AddMemeAccounts();
    var mailbox = new Mailbox();
    builder.Services.AddSingleton<IAccountMailSender>(mailbox);
    builder.Services.AddSingleton<LocalSessions>();
    builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(directory, "library.sqlite")));
    builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(directory, "media"), 1_000_000));
    var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
    fusion.AddWebServer();
    fusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
    builder.Services.AddLocalRpcFormats();
    await using var app = builder.Build();
    await using (var scope = app.Services.CreateAsyncScope())
        await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
    var requests = 0;
    app.UseWebSockets();
    app.UseBoundedWebSockets(512 * 1024);
    app.Use(async (context, next) => { Interlocked.Increment(ref requests); await next(); });
    app.MapRpcWebSocketServer();
    await app.StartAsync();
    try
    {
        var endpoint = new Uri(app.Urls.Single());
        var wrongPin = pin.ToArray();
        wrongPin[0] ^= 0x80;
        await using (var wrong = PinnedFusionClient.Create(endpoint, wrongPin))
        {
            var client = wrong.GetRequiredService<ILocalLibraryApi>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var failed = false;
            try { await client.Login("nobody", "synthetic-password", timeout.Token); }
            catch (OperationCanceledException) { failed = true; }
            if (!failed || Volatile.Read(ref requests) != 0)
                throw new Exception("Incorrect pin reached the RPC server");
        }
        await using (var right = PinnedFusionClient.Create(endpoint, pin))
        {
            var client = right.GetRequiredService<ILocalLibraryApi>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var ct = timeout.Token;
            const string password = "Pass123456!x";
            if (!await client.Register("alice", "alice@example.test", password, ct)
                || !await client.Confirm(mailbox.UserId!, mailbox.Token!, ct)
                || await client.Login("alice", password, ct) is null)
                throw new Exception("Pinned TLS RPC failed");
        }
        var beforeMismatch = Volatile.Read(ref requests);
        var wrongName = new UriBuilder(endpoint) { Host = "localhost" }.Uri;
        await using (var mismatched = PinnedFusionClient.Create(wrongName, pin))
        {
            var client = mismatched.GetRequiredService<ILocalLibraryApi>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var failed = false;
            try { await client.Login("nobody", "synthetic-password", timeout.Token); }
            catch (OperationCanceledException) { failed = true; }
            if (!failed || Volatile.Read(ref requests) != beforeMismatch)
                throw new Exception("Incorrect hostname reached the RPC server");
        }
        try
        {
            using var invalid = PinnedFusionClient.Create(new Uri("http://127.0.0.1/"), pin);
            throw new Exception("HTTP endpoint accepted");
        }
        catch (ArgumentException) { }
        Console.WriteLine("PASS: pinned TLS Fusion RPC; incorrect pin and hostname rejected before HTTP request");
    }
    finally { await app.StopAsync(); }
}
finally
{
    Directory.Delete(directory, recursive: true);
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
