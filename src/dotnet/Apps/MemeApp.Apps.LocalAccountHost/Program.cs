using System.Net;
using System.Xml.Linq;
using ActualLab.Fusion;
using ActualLab.Fusion.Server;
using MemeApp.Apps.LocalAccountHost;
using MemeApp.Common.HostModule;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;
using StackExchange.Redis;

var usersConnection = Environment.GetEnvironmentVariable("MEMEAPP_DEV_USERS_CONNECTION");
var cacheConnection = Environment.GetEnvironmentVariable("MEMEAPP_DEV_CACHE_CONNECTION");
if (!IsLocalUsersConnection(usersConnection) || !IsLocalCacheConnection(cacheConnection))
{
    throw new InvalidOperationException("Explicit local development database and cache settings are required.");
}

var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
{
    Args = [],
    EnvironmentName = Environments.Development,
});
builder.Configuration.Sources.Clear();
builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["ConnectionStrings:users"] = usersConnection,
    ["ConnectionStrings:cache"] = cacheConnection,
});
builder.Logging.ClearProviders();
builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
builder.WebHost.UseStaticWebAssets();
builder.Services.Configure<KeyManagementOptions>(options => options.XmlRepository = new MemoryKeyRepository());
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
var fusion = builder.Services.AddFusion();
fusion.AddWebServer();
var modules = ModulesKeeper.Create<LocalAccountModule>(
    builder,
    builder.Services,
    builder.Configuration,
    builder.Environment,
    fusion);
await modules.ExecutePreActionsAsync().ConfigureAwait(false);
modules.ApplyServicesConfiguration();

var app = builder.Build();
await modules.ExecutePostActionsAsync(app.Services).ConfigureAwait(false);
app.UseFusionSession();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<LocalAccountRoot>().AddInteractiveServerRenderMode();
await app.RunAsync().ConfigureAwait(false);

static bool IsLocalUsersConnection(string? connectionString)
{
    try
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        return connection.Host == "127.0.0.1" &&
            connection.Database?.StartsWith("ma44dev_", StringComparison.Ordinal) == true;
    }
    catch (ArgumentException)
    {
        return false;
    }
}

static bool IsLocalCacheConnection(string? connectionString)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return false;
    }

    try
    {
        var options = ConfigurationOptions.Parse(connectionString);
        return options.EndPoints.Count == 1 &&
            options.EndPoints[0] is IPEndPoint endpoint &&
            endpoint.Address.Equals(IPAddress.Loopback);
    }
    catch (Exception exception) when (exception is ArgumentException or FormatException)
    {
        return false;
    }
}

sealed class MemoryKeyRepository : IXmlRepository
{
    private readonly List<XElement> _elements = [];
    public IReadOnlyCollection<XElement> GetAllElements() => _elements;
    public void StoreElement(XElement element, string friendlyName) => _elements.Add(element);
}
