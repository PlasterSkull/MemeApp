using MemeApp.Common.HostModule;
using MudBlazor.Services;

namespace MemeApp.Apps.UI.Core.App;

public class AppModule : ConfigurationModule
{
    public override void ConfigureServices(ModuleContext context)
    {
        context.Services.AddMudServices();
    }
}
