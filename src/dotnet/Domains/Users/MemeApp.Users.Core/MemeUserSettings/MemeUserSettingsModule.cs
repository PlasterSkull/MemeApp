namespace MemeApp.Users.Core;

[DependsOn<DatabaseModule>]
public class MemeUserSettingsModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.FusionBuilder.AddServer<IMemeUserSettingsBackendService, MemeUserSettingsBackendService>();
    }
}
