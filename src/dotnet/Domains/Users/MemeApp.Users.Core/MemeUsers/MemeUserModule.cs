using ActualLab.Rpc;
using Microsoft.AspNetCore.Identity;

namespace MemeApp.Users.Core;

[DependsOn<DatabaseModule>]
public class MemeUserModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services.AddSingleton<IPasswordHasher<DbMemeUser>, PasswordHasher<DbMemeUser>>();
        // Local callers only: Session must come from the trusted server boundary.
        context.FusionBuilder.AddService<IMemeUserBackendService, MemeUserBackendService>(RpcServiceMode.Local);
    }
}
