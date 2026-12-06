using System.Text.Json;
using System.Net;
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
if (args.Length != 3 || args[0] != "--insecure-disposable-test-only" || args[1] != "--root" || !Path.IsPathFullyQualified(args[2]))
    throw new ArgumentException("Usage: --insecure-disposable-test-only --root <absolute dedicated test directory>");

var root = Path.GetFullPath(args[2]);
Directory.CreateDirectory(root);
var marker = Path.Combine(root, ".memeapp-disposable-test-only");
if (!File.Exists(marker))
{
    if (Directory.EnumerateFileSystemEntries(root).Any())
        throw new InvalidOperationException("The selected directory must be empty or already marked as MemeApp disposable test data.");
    using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
}
var mailbox = Path.Combine(root, "mailbox");
Directory.CreateDirectory(mailbox);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development", Args = [] });
builder.Configuration.Sources.Clear();
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 35544));
builder.Logging.ClearProviders(); // RPC credentials and test email tokens must not be logged.
builder.Services.AddDataProtection();
builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
var accountsConnection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "accounts.sqlite"), Pooling = false }.ToString();
builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite(accountsConnection));
builder.Services.AddMemeAccounts();
builder.Services.AddSingleton<IAccountMailSender>(new DisposableMailbox(mailbox));
builder.Services.AddSingleton(_ => new LocalSessions(Path.Combine(root, "sessions.sqlite")));
builder.Services.AddSingleton(_ => new LibraryStore(Path.Combine(root, "library.sqlite")));
builder.Services.AddSingleton(_ => new ChunkedMediaStore(Path.Combine(root, "media"), 8_000_000));
var fusion = builder.Services.AddFusion(RpcServiceMode.Server);
fusion.AddWebServer();
fusion.AddService<ILocalLibraryApi, LocalLibraryApi>(RpcServiceMode.Server);
await using var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreatedAsync();
app.UseWebSockets();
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
Console.WriteLine("INSECURE TEST SERVER: local processes can connect; use disposable accounts and files only.");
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
