namespace MemeApp.Memes.Core;

[DependsOn<DatabaseModule>]
public class TagModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.FusionBuilder.AddServer<ITagBackendService, TagBackendService>();
    }
}
