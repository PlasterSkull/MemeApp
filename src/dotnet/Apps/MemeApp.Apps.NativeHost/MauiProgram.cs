using Microsoft.Extensions.Logging;
using MudBlazor.Services;
#if DEBUG && MAUI_DEVFLOW
using Microsoft.Maui.DevFlow.Agent;
using Microsoft.Maui.DevFlow.Blazor;
#endif

namespace MemeApp.Apps.NativeHost;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
			});

		builder.Services.AddMauiBlazorWebView();
		builder.Services.AddMudServices();

#if DEBUG && MAUI_DEVFLOW
        builder.AddMauiDevFlowAgent(options =>
        {
            options.EnableFileLogging = false;
            options.EnableNetworkMonitoring = false;
        });
        builder.AddMauiBlazorDevFlowTools();
#endif

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
#endif

		return builder.Build();
	}

}
