using MemeApp.Apps.UI.Core.App;
using MemeApp.Common.HostModule;
using MemeApp.Infrastructure.Caching.Redis;
using MemeApp.Infrastructure.Mail;
using MemeApp.Users.Contracts;
using MemeApp.Users.Core;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ActualLab.Rpc;

namespace MemeApp.Apps.ServerHost.LocalAccount;

[DependsOn<MemeUserModule>]
[DependsOn<RedisCacheModule>]
[DependsOn<MailModule>]
[DependsOn<AppModule>]
public sealed class LocalAccountModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        if (!context.HostEnvironment.IsDevelopment() ||
            Environment.GetEnvironmentVariable("MEMEAPP_LOCAL_ACCOUNT_MODE") != "1")
        {
            throw new InvalidOperationException("Local account composition requires explicit development mode.");
        }

        var fixedCode = context.Configuration["LocalAccount:FixedConfirmationCode"];
        if (!ConfirmationCode.Validate(fixedCode))
        {
            throw new InvalidOperationException("A valid local confirmation code is required.");
        }

        context.Services.Replace(ServiceDescriptor.Singleton<IConfirmationCodeGenerator>(
            new LocalFixedConfirmationCodeGenerator(fixedCode!)));
        context.Services.AddHttpContextAccessor();
        context.Services.AddScoped<LocalPendingConfirmationReader>();
        context.Services.AddScoped<CircuitHandler, LocalSessionCircuitHandler>();
        context.Services.AddSingleton<LocalConfirmationTracker>();
        context.FusionBuilder.AddService<INativeSessionService, LocalNativeSessionService>(RpcServiceMode.Server);
    }
}
