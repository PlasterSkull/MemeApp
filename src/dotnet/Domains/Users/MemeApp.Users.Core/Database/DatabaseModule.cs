using ActualLab.Compliance;
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.EntityFramework.Npgsql;
using Microsoft.Extensions.Configuration;

namespace MemeApp.Users.Core;

public sealed class DatabaseModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        var connectionString = context.Configuration.GetConnectionString("users");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:users is required.");
        }

        context.Services
            .AddDbContextFactory<UsersDbContext>(options => options
                .UseNpgsql(connectionString)
                .UseNpgsqlHintFormatter())
            .AddScoped<UsersDbContextMigrator>();

        // Fusion can include a session-bearing call in its diagnostic messages on replay failure.
        context.HostBuilder.Logging.AddSanitizingLoggerFactory();
        context.FusionBuilder.AddDbAuthService<UsersDbContext, DbSessionInfo, DbMemeUser, long>();
    }
}
