using Microsoft.Extensions.Options;

namespace MemeApp.Memes.Core;

public sealed class DatabaseModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services
            .Configure<MemesDbContextSettings>(context.Configuration.GetSection(nameof(MemesDbContextSettings)))
            .AddDbContextFactory<MemesDbContext>((serviceProvider, options) =>
            {
                var settings = serviceProvider.GetRequiredService<IOptions<MemesDbContextSettings>>().Value;

                options.UseNpgsql(settings.ConnectionString);

                if (context.HostEnvironment.IsDevelopment())
                {
                    options.EnableSensitiveDataLogging();
                }
            })
            .AddDbContextServices<MemesDbContext>(contextBuidler => { })
            .AddScoped<MemesDbContextMigrator>();
    }
}
