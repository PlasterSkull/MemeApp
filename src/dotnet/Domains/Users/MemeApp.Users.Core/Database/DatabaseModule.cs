using ActualLab.DependencyInjection;
using ActualLab.Fusion.Authentication.Services;
using Microsoft.Extensions.Options;

namespace MemeApp.Users.Core;

public sealed class DatabaseModule : AppModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services
            .Configure<UsersDbContextSettings>(context.Configuration.GetSection(nameof(UsersDbContextSettings)))
            .AddDbContextFactory<UsersDbContext>((serviceProvider, options) =>
            {
                var settings = serviceProvider.GetRequiredService<IOptions<UsersDbContextSettings>>().Value;

                options.UseNpgsql(settings.ConnectionString);

                if (context.HostEnvironment.IsDevelopment())
                {
                    options.EnableSensitiveDataLogging();
                }
            })
            .AddDbContextServices<UsersDbContext>(contextBuidler => { /* TODO */ })
            .AddSingleton<DbUserRepo<UsersDbContext, DbMemeUser, long>>()
            .AddAlias<IDbUserRepo<UsersDbContext, DbMemeUser, long>, DbUserRepo>()
            .AddSingleton<DbSessionInfoRepo<UsersDbContext, DbSessionInfo<long>, long>>()
            .AddAlias<IDbSessionInfoRepo<UsersDbContext, DbSessionInfo, long>, DbSessionInfoRepo>()
            .AddScoped<UsersDbContextMigrator>();
    }
}
