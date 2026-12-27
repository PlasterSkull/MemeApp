using System.Net;
using System.Xml.Linq;
using ActualLab.Fusion;
using ActualLab.Fusion.Blazor;
using ActualLab.Fusion.Server;
using ActualLab.Rpc.Server;
using MemeApp.Common.HostModule;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;
using StackExchange.Redis;
using MemeApp.Users.Contracts;

namespace MemeApp.Apps.ServerHost.LocalAccount;

internal static class LocalAccountBootstrap
{
    public static async Task RunAsync()
    {
        var dotnetEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var aspnetEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if ((!IsDevelopment(dotnetEnvironment) && !IsDevelopment(aspnetEnvironment)) ||
            (dotnetEnvironment is not null && !IsDevelopment(dotnetEnvironment)) ||
            (aspnetEnvironment is not null && !IsDevelopment(aspnetEnvironment)))
        {
            throw new InvalidOperationException("Explicit Development environment is required for local accounts.");
        }

        var usersConnection = Environment.GetEnvironmentVariable("MEMEAPP_DEV_USERS_CONNECTION");
        var cacheConnection = Environment.GetEnvironmentVariable("MEMEAPP_DEV_CACHE_CONNECTION");
        var fixedCode = Environment.GetEnvironmentVariable("MEMEAPP_DEV_CONFIRMATION_CODE");
        if (!IsLocalUsersConnection(usersConnection) || !IsLocalCacheConnection(cacheConnection) ||
            !ConfirmationCode.Validate(fixedCode))
        {
            throw new InvalidOperationException("Explicit local development settings and a valid fixed code are required.");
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
            ["LocalAccount:FixedConfirmationCode"] = fixedCode,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.WebHost.UseStaticWebAssets();
        builder.Services.Configure<KeyManagementOptions>(options => options.XmlRepository = new MemoryKeyRepository());
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        var fusion = builder.Services.AddFusion();
        fusion.AddBlazor();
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
        app.UseWebSockets();
        app.UseFusionSession();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapRpcWebSocketServer();
        app.MapRazorComponents<LocalAccountRoot>().AddInteractiveServerRenderMode();
        await app.StartAsync().ConfigureAwait(false);
        foreach (var address in app.Urls)
        {
            Console.WriteLine($"Local account route: {address}/__local_account");
        }

        await app.WaitForShutdownAsync().ConfigureAwait(false);
    }

    private static bool IsDevelopment(string? environment) =>
        string.Equals(environment, Environments.Development, StringComparison.OrdinalIgnoreCase);

    private static bool IsLocalUsersConnection(string? connectionString)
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

    private static bool IsLocalCacheConnection(string? connectionString)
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

    private sealed class MemoryKeyRepository : IXmlRepository
    {
        private readonly List<XElement> _elements = [];
        public IReadOnlyCollection<XElement> GetAllElements() => _elements;
        public void StoreElement(XElement element, string friendlyName) => _elements.Add(element);
    }
}
