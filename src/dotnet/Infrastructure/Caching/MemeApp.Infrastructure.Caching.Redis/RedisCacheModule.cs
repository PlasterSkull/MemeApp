using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.Caching.Contracts;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace MemeApp.Infrastructure.Caching.Redis;

public sealed class RedisCacheModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        var services = context.Services;
        var configuration = context.Configuration;
        var environment = context.HostEnvironment;
        if (services.Any(descriptor =>
            descriptor.ServiceType == typeof(ICacheProvider) ||
            descriptor.ServiceType == typeof(IDistributedCache)))
        {
            throw new InvalidOperationException("A cache is already registered.");
        }

        if (!environment.IsDevelopment() && !environment.IsProduction())
        {
            throw new InvalidOperationException("The Redis cache is not enabled for this environment.");
        }

        var connection = ReadConnection(configuration, environment);
        var options = Options.Create(new RedisCacheOptions
        {
            ConfigurationOptions = connection,
            InstanceName = "memeapp:cache:",
        });
        services.AddSingleton<IDistributedCache>(provider => ActivatorUtilities.CreateInstance<RedisCache>(provider, options));
        services.AddSingleton<ICacheProvider, DistributedCacheAdapter>();
    }

    private static ConfigurationOptions ReadConnection(IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("cache");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("The Redis cache connection string is missing.");
        }

        ConfigurationOptions connection;
        try
        {
            connection = ConfigurationOptions.Parse(connectionString);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            throw new InvalidOperationException("Invalid Redis cache connection string.");
        }

        if (connection.EndPoints.Count == 0)
        {
            throw new InvalidOperationException("The Redis cache connection requires an endpoint.");
        }
        if (environment.IsProduction() && !connection.Ssl)
        {
            throw new InvalidOperationException("The production Redis cache requires TLS.");
        }
        connection.AllowAdmin = false;
        return connection;
    }
}
