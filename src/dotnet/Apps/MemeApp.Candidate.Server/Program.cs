using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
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

// Separate experimental host. It intentionally ignores ASP.NET URL and configuration defaults.
if (args.Length != 1 || args[0] != "--acknowledge-experimental-host")
    throw new InvalidOperationException("Explicit experimental-host acknowledgement is required.");

string Required(string name) =>
    Environment.GetEnvironmentVariable("MEMEAPP_CANDIDATE_" + name) is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
        ? value : throw new InvalidOperationException($"Missing MEMEAPP_CANDIDATE_{name}.");

string AbsoluteFile(string name)
{
    var path = Required(name);
    if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        throw new InvalidOperationException($"{name} must be an existing absolute file path.");
    return path;
}

var root = Required("DATA_DIR");
if (!Path.IsPathFullyQualified(root) || !Directory.Exists(root))
    throw new InvalidOperationException("DATA_DIR must be an existing absolute dedicated directory.");
root = Path.GetFullPath(root);
var marker = Path.Combine(root, ".memeapp-candidate-disposable");
if (!File.Exists(marker))
{
    if (Directory.EnumerateFileSystemEntries(root).Any())
        throw new InvalidOperationException("DATA_DIR must be empty or marked as candidate disposable data.");
    using var markerFile = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
}
var keys = Path.Combine(root, "keys");
Directory.CreateDirectory(keys);
if (!IPAddress.TryParse(Required("BIND_ADDRESS"), out var bindAddress) || !IPAddress.IsLoopback(bindAddress))
    throw new InvalidOperationException("BIND_ADDRESS must be a loopback IP address.");
if (!int.TryParse(Required("PORT"), out var port) || port is < 1 or > 65535)
    throw new InvalidOperationException("PORT must be between 1 and 65535.");
using var tls = X509CertificateLoader.LoadPkcs12FromFile(AbsoluteFile("TLS_PFX"), Required("TLS_PASSWORD"));
using var protection = X509CertificateLoader.LoadPkcs12FromFile(AbsoluteFile("DATA_PROTECTION_PFX"), Required("DATA_PROTECTION_PASSWORD"));
foreach (var certificate in new[] { tls, protection })
    if (!certificate.HasPrivateKey || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow || certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
        throw new InvalidOperationException("Certificates must have private keys and be currently valid.");
using var lease = new FileStream(Path.Combine(root, ".candidate-host.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", Args = [] });
builder.Configuration.Sources.Clear();
builder.Logging.ClearProviders(); // Avoid logging RPC credentials and account mail tokens.
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxConcurrentConnections = 32;
    options.Listen(bindAddress, port, listener => listener.UseHttps(tls));
});
builder.Services.AddDataProtection().SetApplicationName("MemeApp.Candidate")
    .PersistKeysToFileSystem(new DirectoryInfo(keys)).ProtectKeysWithCertificate(protection);
var accounts = new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "accounts.sqlite"), Pooling = false }.ToString();
builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite(accounts));
builder.Services.AddMemeAccounts();
builder.Services.AddSingleton<IAccountMailSender>(new FakeMailbox(Path.Combine(root, "mailbox")));
builder.Services.AddSingleton(_ => new LocalSessions(Path.Combine(root, "sessions.sqlite")));
builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(root, "library.sqlite")));
builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(root, "media"), 256_000_000));
var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
fusion.AddWebServer();
fusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
builder.Services.AddLocalRpcFormats();
await using var app = builder.Build();
// Force key-ring initialization and a round trip before accepting traffic.
var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("MemeApp.Candidate.StartupCheck");
var probePath = Path.Combine(root, ".data-protection-probe");
var probe = File.Exists(probePath) ? await File.ReadAllTextAsync(probePath) : protector.Protect("startup");
if (protector.Unprotect(probe) != "startup")
    throw new InvalidOperationException("Data protection startup check failed.");
if (!File.Exists(probePath))
    await File.WriteAllTextAsync(probePath, probe);
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
app.UseWebSockets();
app.UseBoundedWebSockets(512 * 1024);
app.MapRpcWebSocketServer();
Console.WriteLine("EXPERIMENTAL DISPOSABLE LOOPBACK ONLY: fake mailbox contains unencrypted tokens; use synthetic data only.");
await app.RunAsync();

sealed class FakeMailbox(string directory) : IAccountMailSender
{
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
        => Save("confirmation", address, userId, token, cancellationToken);

    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => Save("reset", address, userId, token, cancellationToken);

    private async Task Save(string kind, string address, string userId, string token, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        await using var file = new FileStream(Path.Combine(directory, $"{Guid.NewGuid():N}.json"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(file, new { kind, address, userId, token }, cancellationToken: cancellationToken);
    }
}
