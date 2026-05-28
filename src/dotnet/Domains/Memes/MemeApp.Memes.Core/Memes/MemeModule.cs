namespace MemeApp.Memes.Core;

[DependsOn<DatabaseModule>]
public class MemeModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.FusionBuilder.AddServer<IMemeBackendService, MemeBackendService>();
    }
}
