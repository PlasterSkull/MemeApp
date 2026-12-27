using Microsoft.Extensions.Logging;
using MudBlazor.Services;
#if DEBUG
using ActualLab.Fusion;
using ActualLab.Rpc;
using MemeApp.Users.Contracts;
#endif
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

#if DEBUG
        var localEndpoint = Environment.GetEnvironmentVariable("MEMEAPP_LOCAL_NATIVE_ENDPOINT");
        if (!string.IsNullOrEmpty(localEndpoint))
        {
            if (!Uri.TryCreate(localEndpoint, UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttp ||
                endpoint.Host != "127.0.0.1" ||
                endpoint.AbsolutePath != "/" ||
                !string.IsNullOrEmpty(endpoint.UserInfo) ||
                !string.IsNullOrEmpty(endpoint.Query) ||
                !string.IsNullOrEmpty(endpoint.Fragment))
            {
                throw new InvalidOperationException("The local native endpoint must be a loopback HTTP origin.");
            }

            var fusion = builder.Services.AddFusion();
            fusion.Rpc.AddWebSocketClient(endpoint);
            fusion.AddClient<INativeSessionService>();
            builder.Services.AddSingleton<NativeSessionManager>();
        }
#endif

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
