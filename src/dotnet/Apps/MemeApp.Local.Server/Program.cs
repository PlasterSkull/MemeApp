using System.Text.Json;
using System.Net;
using System.Security.Cryptography;
using ActualLab.Fusion;
using ActualLab.Fusion.Server;
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using MemeApp.Accounts;
using MemeApp.Library.Server;
using MemeApp.Local.Contracts;
using MemeApp.Local.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

// Explicit opt-in; this executable is not suitable for real accounts or private data.
if (args.Length != 3 || args[0] is not ("--insecure-disposable-test-only" or "--tls-disposable-test-only")
    || args[1] != "--root" || !Path.IsPathFullyQualified(args[2]))
    throw new ArgumentException("Usage: --insecure-disposable-test-only|--tls-disposable-test-only --root <absolute dedicated test directory>");

var useTls = args[0] == "--tls-disposable-test-only";
var root = Path.GetFullPath(args[2]);
Directory.CreateDirectory(root);
var marker = Path.Combine(root, ".memeapp-disposable-test-only");
if (!File.Exists(marker))
{
    if (Directory.EnumerateFileSystemEntries(root).Any())
        throw new InvalidOperationException("The selected directory must be empty or already marked as MemeApp disposable test data.");
    using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
}
using var lease = new FileStream(Path.Combine(root, ".test-host.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
File.WriteAllText(Path.Combine(root, ".test-host.pid"), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
var mailbox = Path.Combine(root, "mailbox");
Directory.CreateDirectory(mailbox);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development", Args = [] });
builder.Configuration.Sources.Clear();
using var certificate = useTls ? TestTlsCertificate.LoadOrCreate(root) : null;
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxConcurrentConnections = 32;
    if (certificate is null)
        options.Listen(IPAddress.Loopback, 35544);
    else
        options.Listen(IPAddress.Loopback, 35545, listener => listener.UseHttps(certificate));
});
builder.Logging.ClearProviders(); // RPC credentials and test email tokens must not be logged.
builder.Services.AddDataProtection();
builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
var accountsConnection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "accounts.sqlite"), Pooling = false }.ToString();
builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite(accountsConnection));
builder.Services.AddMemeAccounts();
builder.Services.AddSingleton<IAccountMailSender>(new DisposableMailbox(mailbox));
builder.Services.AddSingleton(_ => new LocalSessions(Path.Combine(root, "sessions.sqlite")));
builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(root, "library.sqlite")));
builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(root, "media"), 256_000_000));
var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
fusion.AddWebServer();
fusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
builder.Services.AddLocalRpcFormats();
await using var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
app.UseWebSockets();
app.UseBoundedWebSockets(512 * 1024);
app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});
app.MapRpcWebSocketServer();
Console.WriteLine("TEST SERVER ONLY: local processes can connect; use disposable accounts and files only.");
if (certificate is not null)
{
    var pin = Convert.ToHexString(SHA256.HashData(certificate.RawData));
    Console.WriteLine($"TLS test certificate SHA-256 pin: {pin}");
}
else
    Console.WriteLine("WARNING: HTTP without TLS on 127.0.0.1:35544.");
Console.WriteLine("Test messages are written unencrypted to the dedicated mailbox directory.");
await app.RunAsync();

sealed class DisposableMailbox(string directory) : IAccountMailSender
{
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
        => Save("confirmation", address, userId, token, cancellationToken);

    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => Save("reset", address, userId, token, cancellationToken);

    private async Task Save(string kind, string address, string userId, string token, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, $"{Guid.NewGuid():N}.json");
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(file, new { kind, address, userId, token }, cancellationToken: cancellationToken);
        await file.FlushAsync(cancellationToken);
        file.Flush(flushToDisk: true);
    }
}
