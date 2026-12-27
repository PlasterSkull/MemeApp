using MemeApp.Apps.UI.Core.App;
using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.Caching.Redis;
using MemeApp.Infrastructure.Mail.Contracts;
using MemeApp.Users.Core;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace MemeApp.Apps.ServerHost.LocalAccount;

[DependsOn<MemeUserModule>]
[DependsOn<RedisCacheModule>]
[DependsOn<AppModule>]
public sealed class LocalAccountModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services.AddHttpContextAccessor();
        context.Services.AddScoped<LocalPendingConfirmationReader>();
        context.Services.AddScoped<CircuitHandler, LocalSessionCircuitHandler>();
        context.Services.AddSingleton<LocalMailbox>();
        context.Services.AddSingleton<IMailSender>(provider => provider.GetRequiredService<LocalMailbox>());
    }
}
