using Microsoft.Extensions.Logging;
using ActualLab.Fusion;
using ActualLab.Rpc;
using MemeApp.Demo.Contracts;

namespace MemeApp.Apps.Mobile;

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
		AddDemoServices(builder.Services);

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
#endif

		return builder.Build();
	}

	public static void AddDemoServices(IServiceCollection services)
	{
		var fusion = services.AddFusion();
		fusion.Rpc.AddWebSocketClient("http://127.0.0.1:35543/");
		fusion.AddClient<IDemoLibrary>();
	}
}
