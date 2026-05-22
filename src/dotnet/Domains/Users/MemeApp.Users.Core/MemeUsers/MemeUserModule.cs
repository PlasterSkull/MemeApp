namespace MemeApp.Users.Core;

[DependsOn<DatabaseModule>]
public class MemeUserModule : AppModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.FusionBuilder
            .AddServer<IMemeUserBackendService, MemeUserBackendService>();
    }
}
