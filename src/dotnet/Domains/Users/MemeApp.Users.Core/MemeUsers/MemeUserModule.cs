using ActualLab.Rpc;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MemeApp.Users.Core;

[DependsOn<DatabaseModule>]
public class MemeUserModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services.AddSingleton<IPasswordHasher<DbMemeUser>, PasswordHasher<DbMemeUser>>();
        context.Services.TryAddSingleton<IConfirmationCodeGenerator, RandomConfirmationCodeGenerator>();
        // Local callers only: Session must come from the trusted server boundary.
        context.FusionBuilder.AddService<IMemeUserBackendService, MemeUserBackendService>(RpcServiceMode.Local);
    }
}
